using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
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

        public string Language { get; }
        public bool TranslateToEnglish { get; }
        public int ThreadCount { get; }

        public WhisperTranscriptionService(
            string modelPath,
            string language = "ko",
            bool translateToEnglish = false,
            int threadCount = 0)
        {
            if (string.IsNullOrWhiteSpace(modelPath)) throw new ArgumentNullException(nameof(modelPath));
            m_modelPath = modelPath;
            Language = string.IsNullOrWhiteSpace(language) ? "ko" : language.Trim();
            TranslateToEnglish = translateToEnglish;
            ThreadCount = threadCount > 0 ? threadCount : Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        }

        public async IAsyncEnumerable<TranscriptionResultDTO> TranscribeAsync(
            string audioPath,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (!File.Exists(m_modelPath)) throw new FileNotFoundException("모델 파일 부재");

            WhisperFactory factory;
            lock (m_factoryLock)
            {
                m_factory ??= WhisperFactory.FromPath(m_modelPath);
                factory = m_factory;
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
            using var ms = new MemoryStream(wavData);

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

        public void Dispose()
        {
            lock (m_factoryLock)
            {
                m_factory?.Dispose();
                m_factory = null;
            }
        }
    }
}
