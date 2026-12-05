using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Whisper.net;
using VideoToText.Core;

namespace VideoToText.Infrastructure
{
    public class WhisperTranscriptionService : ITranscriptionService, IDisposable
    {
        private readonly string m_modelPath;
        private readonly object m_factoryLock = new object();
        private WhisperFactory? m_factory;
        private WhisperVadFactory? m_vadFactory;

        public string Language { get; }
        public bool TranslateToEnglish { get; }
        public int ThreadCount { get; }
        public bool UseVad { get; }
        public string? VadModelPath { get; }

        public WhisperTranscriptionService(
            string modelPath,
            string language = "ko",
            bool translateToEnglish = false,
            int threadCount = 0,
            bool useVad = false,
            string? vadModelPath = null)
        {
            if (string.IsNullOrWhiteSpace(modelPath)) throw new ArgumentNullException(nameof(modelPath));
            m_modelPath = modelPath;
            Language = string.IsNullOrWhiteSpace(language) ? "ko" : language.Trim();
            TranslateToEnglish = translateToEnglish;
            ThreadCount = threadCount > 0 ? threadCount : Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
            UseVad = useVad;
            VadModelPath = vadModelPath;
        }

        public async IAsyncEnumerable<TranscriptionResultDTO> TranscribeAsync(
            string audioPath,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (!File.Exists(m_modelPath)) throw new FileNotFoundException("모델 파일 부재");

            WhisperFactory factory;
            WhisperVadFactory? vadFactory = null;
            lock (m_factoryLock)
            {
                m_factory ??= WhisperFactory.FromPath(m_modelPath);
                factory = m_factory;

                if (UseVad && !string.IsNullOrWhiteSpace(VadModelPath) && File.Exists(VadModelPath))
                {
                    m_vadFactory ??= WhisperVadFactory.FromPath(VadModelPath);
                    vadFactory = m_vadFactory;
                }
            }

            var builder = factory.CreateBuilder()
                .WithThreads(ThreadCount);

            if (string.IsNullOrWhiteSpace(Language) || string.Equals(Language, "auto", StringComparison.OrdinalIgnoreCase))
            {
                builder = builder.WithLanguageDetection();
            }
            else
            {
                builder = builder.WithLanguage(Language);
            }

            if (TranslateToEnglish)
            {
                builder = builder.WithTranslate();
            }

            using var processor = builder.Build();
            byte[] wavData = await File.ReadAllBytesAsync(audioPath, cancellationToken);

            if (vadFactory != null)
            {
                using var vadProcessor = vadFactory.CreateBuilder()
                    .WithThreshold(0.5f)
                    .Build();

                using var vadStream = new MemoryStream(wavData, writable: false);
                var vadSegments = await vadProcessor.DetectSpeechAsync(vadStream, cancellationToken);
                if (vadSegments.Count == 0)
                {
                    yield break;
                }

                TimeSpan totalDuration = GetWavDuration(wavData);
                var rawWindows = vadSegments.Select(s => (s.Start, s.End)).ToList();
                var mergedWindows = MergeVadWindows(rawWindows, totalDuration);

                foreach (var window in mergedWindows)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    byte[] slicedWav = SlicePcm16MonoWav(wavData, window.Start, window.End);
                    if (slicedWav.Length <= 44) continue;

                    using var windowMs = new MemoryStream(slicedWav, writable: false);
                    await foreach (var segment in processor.ProcessAsync(windowMs, cancellationToken))
                    {
                        string text = segment.Text?.Trim() ?? string.Empty;
                        if (string.IsNullOrEmpty(text)) continue;

                        yield return new TranscriptionResultDTO
                        {
                            Text = text,
                            Start = window.Start + segment.Start,
                            End = window.Start + segment.End,
                            Probability = segment.Probability
                        };
                    }
                }
                yield break;
            }

            using var ms = new MemoryStream(wavData, writable: false);
            await foreach (var segment in processor.ProcessAsync(ms, cancellationToken))
            {
                string text = segment.Text?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(text)) continue;

                yield return new TranscriptionResultDTO
                {
                    Text = text,
                    Start = segment.Start,
                    End = segment.End,
                    Probability = segment.Probability
                };
            }
        }

        internal static List<(TimeSpan Start, TimeSpan End)> MergeVadWindows(
            IReadOnlyList<(TimeSpan Start, TimeSpan End)> rawWindows,
            TimeSpan totalDuration,
            double paddingSeconds = 0.2,
            double mergeGapSeconds = 1.0)
        {
            var result = new List<(TimeSpan Start, TimeSpan End)>();
            if (rawWindows == null || rawWindows.Count == 0 || totalDuration <= TimeSpan.Zero)
            {
                return result;
            }

            TimeSpan pad = TimeSpan.FromSeconds(Math.Max(0, paddingSeconds));
            TimeSpan mergeGap = TimeSpan.FromSeconds(Math.Max(0, mergeGapSeconds));

            var padded = rawWindows
                .Select(w =>
                {
                    TimeSpan rawStart = w.Start <= w.End ? w.Start : w.End;
                    TimeSpan rawEnd = w.End >= w.Start ? w.End : w.Start;
                    TimeSpan start = rawStart > pad ? rawStart - pad : TimeSpan.Zero;
                    TimeSpan end = rawEnd + pad < totalDuration ? rawEnd + pad : totalDuration;
                    if (start > totalDuration) start = totalDuration;
                    if (end < start) end = start;
                    return (Start: start, End: end);
                })
                .Where(w => w.End > w.Start)
                .OrderBy(w => w.Start)
                .ThenBy(w => w.End)
                .ToList();

            foreach (var current in padded)
            {
                if (result.Count == 0)
                {
                    result.Add(current);
                    continue;
                }

                var previous = result[result.Count - 1];
                if (current.Start <= previous.End + mergeGap)
                {
                    TimeSpan newEnd = current.End > previous.End ? current.End : previous.End;
                    result[result.Count - 1] = (previous.Start, newEnd);
                }
                else
                {
                    result.Add(current);
                }
            }

            return result;
        }

        internal static byte[] SlicePcm16MonoWav(byte[] wavBytes, TimeSpan start, TimeSpan end)
        {
            if (wavBytes == null || wavBytes.Length < 44)
            {
                throw new InvalidDataException("유효한 WAV 데이터가 아닙니다.");
            }

            if (!TryParseWavLayout(wavBytes, out int sampleRate, out short channels, out short bitsPerSample, out int dataOffset, out int dataSize))
            {
                throw new InvalidDataException("RIFF/WAVE fmt 또는 data 청크를 찾을 수 없습니다.");
            }

            int blockAlign = Math.Max(1, channels * (bitsPerSample / 8));
            int byteRate = Math.Max(1, sampleRate * blockAlign);

            TimeSpan clampedStart = start < TimeSpan.Zero ? TimeSpan.Zero : start;
            TimeSpan clampedEnd = end < clampedStart ? clampedStart : end;

            int startOffset = AlignToBlock((long)(clampedStart.TotalSeconds * byteRate), blockAlign, dataSize);
            int endOffset = AlignToBlock((long)(clampedEnd.TotalSeconds * byteRate), blockAlign, dataSize);
            if (endOffset < startOffset) endOffset = startOffset;

            int sliceLength = Math.Max(0, endOffset - startOffset);
            byte[] output = new byte[44 + sliceLength];

            using (var ms = new MemoryStream(output))
            using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + sliceLength);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write(channels);
                bw.Write(sampleRate);
                bw.Write(sampleRate * blockAlign);
                bw.Write((short)blockAlign);
                bw.Write(bitsPerSample);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(sliceLength);
            }

            if (sliceLength > 0)
            {
                Buffer.BlockCopy(wavBytes, dataOffset + startOffset, output, 44, sliceLength);
            }

            return output;
        }

        private static TimeSpan GetWavDuration(byte[] wavBytes)
        {
            if (!TryParseWavLayout(wavBytes, out int sampleRate, out short channels, out short bitsPerSample, out _, out int dataSize))
            {
                return TimeSpan.Zero;
            }

            int byteRate = Math.Max(1, sampleRate * channels * (bitsPerSample / 8));
            return TimeSpan.FromSeconds((double)dataSize / byteRate);
        }

        private static int AlignToBlock(long byteOffset, int blockAlign, int maxDataSize)
        {
            long clamped = Math.Clamp(byteOffset, 0, maxDataSize);
            return (int)(clamped - (clamped % blockAlign));
        }

        private static bool TryParseWavLayout(
            byte[] wavBytes,
            out int sampleRate,
            out short channels,
            out short bitsPerSample,
            out int dataOffset,
            out int dataSize)
        {
            sampleRate = 16000;
            channels = 1;
            bitsPerSample = 16;
            dataOffset = 0;
            dataSize = 0;

            if (wavBytes.Length < 12 ||
                Encoding.ASCII.GetString(wavBytes, 0, 4) != "RIFF" ||
                Encoding.ASCII.GetString(wavBytes, 8, 4) != "WAVE")
            {
                return false;
            }

            bool foundFmt = false;
            bool foundData = false;
            int offset = 12;

            while (offset + 8 <= wavBytes.Length)
            {
                string chunkId = Encoding.ASCII.GetString(wavBytes, offset, 4);
                int chunkSize = BitConverter.ToInt32(wavBytes, offset + 4);
                int payloadOffset = offset + 8;
                if (chunkSize < 0 || payloadOffset > wavBytes.Length) break;

                if (chunkId == "fmt " && chunkSize >= 16 && payloadOffset + 16 <= wavBytes.Length)
                {
                    channels = BitConverter.ToInt16(wavBytes, payloadOffset + 2);
                    sampleRate = BitConverter.ToInt32(wavBytes, payloadOffset + 4);
                    bitsPerSample = BitConverter.ToInt16(wavBytes, payloadOffset + 14);
                    foundFmt = true;
                }
                else if (chunkId == "data")
                {
                    dataOffset = payloadOffset;
                    dataSize = Math.Min(chunkSize, wavBytes.Length - payloadOffset);
                    foundData = true;
                    break;
                }

                offset = payloadOffset + chunkSize + (chunkSize % 2);
            }

            return foundFmt && foundData;
        }

        public void Dispose()
        {
            lock (m_factoryLock)
            {
                m_vadFactory?.Dispose();
                m_vadFactory = null;
                m_factory?.Dispose();
                m_factory = null;
            }
        }
    }
}
