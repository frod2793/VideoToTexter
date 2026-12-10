using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VideoToText.Application;
using VideoToText.Avalonia.Services;
using VideoToText.Avalonia.ViewModels;
using VideoToText.Core;
using VideoToText.Infrastructure;
using Xabe.FFmpeg;

namespace VideoToText.Checks;

internal static class ImprovementChecks
{
    private sealed class CancellableBlockingAudioExtractor : IAudioExtractor
    {
        private readonly TaskCompletionSource<bool> m_started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> m_release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => m_started.Task;
        public void Release() => m_release.TrySetResult(true);

        public async Task<bool> ExtractAudioAsync(string videoFilePath, string outputAudioPath, TimeSpan? startTime = null, TimeSpan? duration = null)
        {
            string? dir = Path.GetDirectoryName(outputAudioPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outputAudioPath, "RIFF fake wav");
            m_started.TrySetResult(true);
            await m_release.Task;
            return true;
        }
    }

    private sealed class CancellableFakeTranscriber : ITranscriptionService
    {
        private readonly TaskCompletionSource<bool> m_started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Started => m_started.Task;

        public async IAsyncEnumerable<TranscriptionResultDTO> TranscribeAsync(
            string audioFilePath,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            m_started.TrySetResult(true);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            yield break;
        }
    }

    internal static async Task CheckSrtOver24HoursAsync()
    {
        string tempDir = CreateTempDir();
        try
        {
            string srtPath = Path.Combine(tempDir, "long.srt");
            var segments = new[]
            {
                new TranscriptionResultDTO
                {
                    Start = new TimeSpan(25, 1, 2) + TimeSpan.FromMilliseconds(345),
                    End = new TimeSpan(25, 1, 5) + TimeSpan.FromMilliseconds(678),
                    Text = "25시간 경계 자막"
                }
            };

            await new SrtSubtitleExporter().ExportAsync(segments, srtPath);
            string content = File.ReadAllText(srtPath);
            Assert(content.Contains("25:01:02,345 --> 25:01:05,678", StringComparison.Ordinal),
                $"24시간 이상 SRT 포맷 오류: {content}");
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    internal static async Task CheckVttAndJsonExportersAsync()
    {
        string tempDir = CreateTempDir();
        try
        {
            var vttExporter = new VttSubtitleExporter();
            var jsonExporter = new JsonSubtitleExporter();
            Assert(vttExporter.FileExtension == ".vtt", "VTT 확장자 불일치");
            Assert(jsonExporter.FileExtension == ".json", "JSON 확장자 불일치");

            var segments = new[]
            {
                new TranscriptionResultDTO
                {
                    Start = TimeSpan.FromSeconds(1.25),
                    End = TimeSpan.FromSeconds(3.5),
                    Probability = 0.9123f,
                    Text = "인용부호 \"테스트\"\n줄바꿈"
                }
            };

            string vttPath = Path.Combine(tempDir, "out.vtt");
            string jsonPath = Path.Combine(tempDir, "out.json");
            await vttExporter.ExportAsync(segments, vttPath);
            await jsonExporter.ExportAsync(segments, jsonPath);

            string vttText = File.ReadAllText(vttPath);
            Assert(vttText.StartsWith("WEBVTT", StringComparison.Ordinal), "VTT 헤더 누락");
            Assert(vttText.Contains("00:00:01.250 --> 00:00:03.500", StringComparison.Ordinal), "VTT 타임스탬프 오류");

            string jsonText = File.ReadAllText(jsonPath);
            using var doc = JsonDocument.Parse(jsonText);
            Assert(doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() == 1, "JSON 배열 파싱 오류");
            string parsedText = doc.RootElement[0].GetProperty("text").GetString() ?? string.Empty;
            Assert(parsedText == "인용부호 \"테스트\"\n줄바꿈", $"JSON 이스케이프 복원 불일치: {parsedText}");
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    internal static async Task CheckExportConflictPoliciesAsync(string ffmpegPath)
    {
        string tempDir = CreateTempDir();
        try
        {
            FFmpeg.SetExecutablesPath(Path.GetDirectoryName(ffmpegPath)!);
            string mediaPath = Path.Combine(tempDir, "sample.wav");
            await GenerateSilentWavAsync(ffmpegPath, mediaPath);

            string outDir = Path.Combine(tempDir, "out");
            Directory.CreateDirectory(outDir);
            string existingTxt = Path.Combine(outDir, "sample.txt");
            File.WriteAllText(existingTxt, "original");

            var app = new VideoToTextApp(
                new FakeAudioExtractor(true),
                new FakeTranscriptionService(),
                new ISubtitleExportService[] { new PlainTextExporter() });

            // 1. AutoRename: sample_1.txt 생성, sample.txt 보존
            IReadOnlyList<string>? renamedFiles = null;
            await app.RunAsync(
                mediaPath,
                outputDirectory: outDir,
                conflictPolicy: ExportConflictPolicy.AutoRename,
                onExportCompleted: files => renamedFiles = files);

            string renamedTxt = Path.Combine(outDir, "sample_1.txt");
            Assert(File.ReadAllText(existingTxt) == "original", "AutoRename 중 기존 파일 훼손");
            Assert(File.Exists(renamedTxt), "AutoRename 결과 파일 미생성");
            Assert(renamedFiles != null && renamedFiles.Contains(renamedTxt), "AutoRename 콜백 경로 불일치");

            // 2. Overwrite: sample.txt 덮어쓰기
            await app.RunAsync(
                mediaPath,
                outputDirectory: outDir,
                conflictPolicy: ExportConflictPolicy.Overwrite);
            Assert(File.ReadAllText(existingTxt).Contains("테스트 자막입니다.", StringComparison.Ordinal), "Overwrite 결과 반영 실패");
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    internal static async Task CheckCancelCurrentJobAsync()
    {
        string tempDir = CreateTempDir();
        try
        {
            string f1 = Path.Combine(tempDir, "job1.mp4");
            string f2 = Path.Combine(tempDir, "job2.mp4");
            File.WriteAllText(f1, "dummy1");
            File.WriteAllText(f2, "dummy2");
            // Create valid media check via fake extractor + bypass GetMediaInfo? Note VideoToTextApp calls FFmpeg.GetMediaInfo.
            // Use real tiny wav generated if ffmpeg is available, or create via ffmpeg? Wait: CheckCancelCurrentJob runs even without --require-ffmpeg.
            // Let's generate minimal valid 44-byte+ PCM WAV file in C# so FFmpeg.GetMediaInfo succeeds if ffmpeg is present, OR test when ffmpeg is ready.
            WriteMinimalWavFile(f1);
            WriteMinimalWavFile(f2);

            var transcriber1 = new CancellableFakeTranscriber();
            var job1Completed = new TaskCompletionSource<JobStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
            var job2Completed = new TaskCompletionSource<JobStatus>(TaskCreationOptions.RunContinuationsAsynchronously);

            var manager = new JobQueueManager(job =>
            {
                ITranscriptionService stt = job.VideoPath == f1 ? transcriber1 : new FakeTranscriptionService();
                return new VideoToTextApp(new FakeAudioExtractor(true), stt, new ISubtitleExportService[] { new PlainTextExporter() });
            });

            var dto1 = new TranscriptionJobDTO { VideoPath = f1, OutputPath = tempDir, ExportSrt = false, ExportTxt = true };
            var dto2 = new TranscriptionJobDTO { VideoPath = f2, OutputPath = tempDir, ExportSrt = false, ExportTxt = true };

            manager.JobUpdated += j =>
            {
                if (j.Id == dto1.Id && (j.Status == JobStatus.Cancelled || j.Status == JobStatus.Failed || j.Status == JobStatus.Completed))
                {
                    job1Completed.TrySetResult(j.Status);
                }
                if (j.Id == dto2.Id && (j.Status == JobStatus.Cancelled || j.Status == JobStatus.Failed || j.Status == JobStatus.Completed))
                {
                    job2Completed.TrySetResult(j.Status);
                }
            };

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            _ = manager.StartBackgroundWorkerAsync(cts.Token);
            manager.AddJob(dto1);
            manager.AddJob(dto2);
            manager.ResumeProcessing();

            await transcriber1.Started.WaitAsync(cts.Token);
            manager.CancelCurrentJob();

            JobStatus status1 = await job1Completed.Task.WaitAsync(cts.Token);
            JobStatus status2 = await job2Completed.Task.WaitAsync(cts.Token);

            Assert(status1 == JobStatus.Cancelled, $"첫 작업 상태가 Cancelled가 아님: {status1}");
            Assert(status2 == JobStatus.Completed, $"두 번째 작업이 이어서 Completed 되지 않음: {status2}");
            manager.StopProcessing();
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    internal static Task CheckRetryAndMoveJobAsync()
    {
        var manager = new JobQueueManager(() => throw new InvalidOperationException("미호출"));
        var job1 = new TranscriptionJobDTO { VideoPath = "a.mp4", Status = JobStatus.Failed, Progress = 42, StatusMessage = "에러" };
        var job2 = new TranscriptionJobDTO { VideoPath = "b.mp4", Status = JobStatus.Pending };
        var job3 = new TranscriptionJobDTO { VideoPath = "c.mp4", Status = JobStatus.Running };

        manager.AddJob(job1);
        manager.AddJob(job2);
        manager.AddJob(job3);

        Assert(manager.RetryJob(job1.Id), "Failed 작업 RetryJob 실패");
        Assert(job1.Status == JobStatus.Pending && job1.Progress == 0, "RetryJob 후 상태/진행률 초기화 실패");

        Assert(manager.MoveJob(job2.Id, -1), "Pending 작업 위로 이동 실패");
        Assert(manager.Jobs[0].Id == job2.Id && manager.Jobs[1].Id == job1.Id, "MoveJob 순서 변경 불일치");

        Assert(!manager.MoveJob(job3.Id, -1), "Running 작업 이동이 허용됨");
        Assert(!manager.MoveJob(job1.Id, 1), "Running 작업 자리와 교환이 허용됨");
        return Task.CompletedTask;
    }

    internal static Task CheckWhisperServiceOptionsAsync()
    {
        using var autoSvc = new WhisperTranscriptionService("dummy.bin", language: "auto", translateToEnglish: true, threadCount: 4);
        Assert(autoSvc.Language == "auto", "Language 설정 불일치");
        Assert(autoSvc.TranslateToEnglish, "TranslateToEnglish 설정 불일치");
        Assert(autoSvc.ThreadCount == 4, "ThreadCount 설정 불일치");

        using var defaultSvc = new WhisperTranscriptionService("dummy.bin");
        Assert(defaultSvc.Language == "ko", "기본 Language 불일치");
        Assert(!defaultSvc.TranslateToEnglish, "기본 TranslateToEnglish 불일치");
        Assert(defaultSvc.ThreadCount >= 1, "기본 ThreadCount가 1 미만");
        return Task.CompletedTask;
    }

    internal static Task CheckUserSettingsPersistenceAsync()
    {
        string tempDir = CreateTempDir();
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var original = new UserSettings
            {
                OutputPath = "/tmp/output",
                SelectedModel = "ggml-small.bin",
                Language = "en",
                TranslateToEnglish = true,
                ThreadCount = 4,
                UseMetalGpu = true,
                ConflictPolicy = ExportConflictPolicy.AutoRename,
                ExportSrt = true,
                ExportTxt = false,
                ExportVtt = true,
                ExportJson = true,
                WindowWidth = 1100,
                WindowHeight = 800
            };

            UserSettingsService.Save(original, settingsPath);
            UserSettings loaded = UserSettingsService.Load(settingsPath);
            Assert(loaded.OutputPath == original.OutputPath, "OutputPath 로드 불일치");
            Assert(loaded.SelectedModel == original.SelectedModel, "SelectedModel 로드 불일치");
            Assert(loaded.Language == "en" && loaded.TranslateToEnglish, "언어/번역 설정 로드 불일치");
            Assert(loaded.ConflictPolicy == ExportConflictPolicy.AutoRename, "ConflictPolicy 로드 불일치");
            Assert(loaded.ExportVtt && loaded.ExportJson && !loaded.ExportTxt, "Export 포맷 로드 불일치");

            File.WriteAllText(settingsPath, "{ broken json");
            UserSettings fallback = UserSettingsService.Load(settingsPath);
            Assert(fallback.Language == "ko" && fallback.ExportSrt, "손상된 JSON 폴백 실패");
            return Task.CompletedTask;
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    internal static Task CheckExpandedMediaAndPerJobModelValidationAsync()
    {
        foreach (string path in new[] { "clip.webm", "audio.flac", "voice.ogg", "rec.aac" })
        {
            Assert(MainWindowViewModel.IsSupportedMediaPath(path), $"확장 포맷 거부됨: {path}");
        }

        string tempDir = CreateTempDir();
        try
        {
            string validModel = Path.Combine(tempDir, "ggml-base.bin");
            File.WriteAllText(validModel, "dummy");

            var jobs = new[]
            {
                new TranscriptionJobDTO { VideoPath = "a.mp4", ModelName = "ggml-base.bin", Status = JobStatus.Pending },
                new TranscriptionJobDTO { VideoPath = "b.mp4", ModelName = "ggml-missing.bin", Status = JobStatus.Completed }
            };

            // Pending 작업의 모델만 유효하면 통과해야 함
            string? ok = MainWindowViewModel.ValidatePendingJobModels(jobs, name => name == "ggml-base.bin" ? validModel : null);
            Assert(ok == null, $"유효한 Pending 작업 검증 실패: {ok}");

            // Pending 작업 모델이 누락되면 실패 메시지 반환
            var missingJobs = new[]
            {
                new TranscriptionJobDTO { VideoPath = "a.mp4", ModelName = "ggml-missing.bin", Status = JobStatus.Pending }
            };
            string? err = MainWindowViewModel.ValidatePendingJobModels(missingJobs, _ => null);
            Assert(!string.IsNullOrEmpty(err), "누락된 Pending 모델이 검출되지 않음");
            return Task.CompletedTask;
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    internal static Task CheckWindowsDshowRecorderAsync()
    {
        const string sampleStderr = """
            [dshow @ 000001] "Integrated Camera" (video)
            [dshow @ 000001]   Alternative name "@device_pnp_..."
            [dshow @ 000001] "Microphone Array (Realtek(R) Audio)" (audio)
            [dshow @ 000001]   Alternative name "@device_cm_..."
            [dshow @ 000001] "마이크 (USB Audio Device)" (audio)
            """;

        IReadOnlyList<AudioInputDevice> devices = FFmpegMicrophoneRecorder.ParseWindowsDshowAudioDevices(sampleStderr);
        Assert(devices.Count == 3, $"Windows 장치 개수 불일치: {devices.Count}");
        Assert(devices[0].Index is null && devices[0].Name == "시스템 기본 마이크", "기본 마이크 항목 누락");
        Assert(devices[1].Name == "Microphone Array (Realtek(R) Audio)", $"첫 번째 마이크 이름 불일치: {devices[1].Name}");
        Assert(devices[2].Name == "마이크 (USB Audio Device)", $"두 번째 마이크 이름 불일치: {devices[2].Name}");

        IReadOnlyList<string> args = FFmpegMicrophoneRecorder.BuildWindowsRecordingArguments(
            "Microphone Array (Realtek(R) Audio)",
            @"C:\temp\rec.m4a.part");
        string joined = string.Join(" ", args);
        Assert(joined.Contains("-f dshow -i audio=Microphone Array (Realtek(R) Audio)", StringComparison.Ordinal),
            $"Windows dshow 인자 오류: {joined}");
        Assert(joined.Contains("-vn -c:a aac -b:a 128k -f ipod C:\\temp\\rec.m4a.part", StringComparison.Ordinal),
            $"Windows 출력 인자 오류: {joined}");

        return Task.CompletedTask;
    }

    internal static Task CheckQuantizedAndCustomModelsAsync()
    {
        Assert(ModelStorageService.Catalog.Any(c => c.FileName == "ggml-large-v3-turbo-q5_0.bin"), "q5_0 카탈로그 누락");
        Assert(ModelStorageService.Catalog.Any(c => c.FileName == "ggml-large-v3-turbo-q8_0.bin"), "q8_0 카탈로그 누락");

        string tempDir = CreateTempDir();
        try
        {
            string primaryDir = Path.Combine(tempDir, "Primary");
            string sourceDir = Path.Combine(tempDir, "Source");
            Directory.CreateDirectory(primaryDir);
            Directory.CreateDirectory(sourceDir);

            // Silero VAD 모델은 커스텀 Whisper 모델 목록에서 제외되어야 함
            File.WriteAllText(Path.Combine(primaryDir, ModelStorageService.VadModelFileName), "vad_dummy");

            string customSource = Path.Combine(sourceDir, "whisper-large-v3-turbo-ko-q5_0.bin");
            File.WriteAllBytes(customSource, new byte[2048]);
            string imported = ModelStorageService.ImportLocalModel(customSource, primaryDir);
            Assert(imported == "whisper-large-v3-turbo-ko-q5_0.bin", "로컬 모델 가져오기 파일명 불일치");
            Assert(File.Exists(Path.Combine(primaryDir, imported)), "로컬 모델 복사본 부재");

            var customList = ModelStorageService.DiscoverCustomModels(primaryDir, Path.Combine(tempDir, "Legacy"));
            Assert(customList.Count == 1 && customList[0].FileName == imported,
                $"커스텀 모델 탐색 불일치: {customList.Count}");
            return Task.CompletedTask;
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    internal static Task CheckVadWindowMergeAndWavSliceAsync()
    {
        var rawWindows = new List<(TimeSpan Start, TimeSpan End)>
        {
            (TimeSpan.FromSeconds(1.0), TimeSpan.FromSeconds(2.0)),
            (TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(4.0)), // 0.5s gap <= 1.0s mergeGap => 병합
            (TimeSpan.FromSeconds(8.0), TimeSpan.FromSeconds(9.5))  // 4.0s gap > 1.0s => 분리 유지
        };

        var merged = WhisperTranscriptionService.MergeVadWindows(
            rawWindows,
            totalDuration: TimeSpan.FromSeconds(10.0),
            paddingSeconds: 0.2,
            mergeGapSeconds: 1.0);

        Assert(merged.Count == 2, $"VAD 구간 병합 개수 불일치: {merged.Count}");
        Assert(Math.Abs(merged[0].Start.TotalSeconds - 0.8) < 0.01 && Math.Abs(merged[0].End.TotalSeconds - 4.2) < 0.01,
            $"첫 병합 구간 불일치: {merged[0]}");
        Assert(Math.Abs(merged[1].Start.TotalSeconds - 7.8) < 0.01 && Math.Abs(merged[1].End.TotalSeconds - 9.7) < 0.01,
            $"두 번째 구간 불일치: {merged[1]}");

        string tempDir = CreateTempDir();
        try
        {
            string wavPath = Path.Combine(tempDir, "one_sec.wav");
            // 1.0초 16kHz mono 16-bit PCM = 32000 bytes
            const int oneSecBytes = 32000;
            using (var fs = new FileStream(wavPath, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + oneSecBytes);
                bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)1);
                bw.Write(16000);
                bw.Write(32000);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                bw.Write(oneSecBytes);
                bw.Write(new byte[oneSecBytes]);
            }

            byte[] wavBytes = File.ReadAllBytes(wavPath);
            byte[] sliced = WhisperTranscriptionService.SlicePcm16MonoWav(
                wavBytes,
                TimeSpan.FromSeconds(0.25),
                TimeSpan.FromSeconds(0.75));
            // 0.5초 = 16000 bytes + 44-byte header
            Assert(sliced.Length == 44 + 16000, $"슬라이싱된 WAV 길이 불일치: {sliced.Length}");
            Assert(System.Text.Encoding.ASCII.GetString(sliced, 0, 4) == "RIFF" &&
                   System.Text.Encoding.ASCII.GetString(sliced, 8, 4) == "WAVE", "슬라이싱 WAV 헤더 손상");
            return Task.CompletedTask;
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    internal static Task CheckVadSettingsAndServiceOptionsAsync()
    {
        string tempDir = CreateTempDir();
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var settings = new UserSettings { UseVad = true };
            UserSettingsService.Save(settings, settingsPath);
            UserSettings loaded = UserSettingsService.Load(settingsPath);
            Assert(loaded.UseVad, "UseVad 설정 영속화 실패");

            using var svc = new WhisperTranscriptionService(
                "dummy.bin",
                language: "ko",
                translateToEnglish: false,
                threadCount: 2,
                useVad: true,
                vadModelPath: "/tmp/ggml-silero-v6.2.0.bin");
            Assert(svc.UseVad && svc.VadModelPath == "/tmp/ggml-silero-v6.2.0.bin", "WhisperTranscriptionService VAD 옵션 불일치");
            return Task.CompletedTask;
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    internal static Task CheckUpdateVersionParsingAsync()
    {
        Assert(GitHubUpdateService.TryParseVersion("v1.3.0", out Version v130) && v130 == new Version(1, 3, 0, 0), "v1.3.0 파싱 실패");
        Assert(GitHubUpdateService.TryParseVersion("1.4.2-beta+abc", out Version v142) && v142 == new Version(1, 4, 2, 0), "프리릴리즈 버전 파싱 실패");
        Assert(GitHubUpdateService.IsNewerVersion("1.3.0", "v1.4.0"), "신규 버전 비교 실패");
        Assert(!GitHubUpdateService.IsNewerVersion("1.3.0", "v1.3.0"), "동일 버전이 신규로 판정됨");
        Assert(!GitHubUpdateService.IsNewerVersion("1.3.0", "v1.2.9"), "이전 버전이 신규로 판정됨");
        return Task.CompletedTask;
    }

    internal static Task CheckReleaseJsonAndShaExtractionAsync()
    {
        const string sampleShaMac = "a80bae3bac4122bb2a6d29e35b077c247de95612f4ff75c3b9b1ffeef495bc95";
        const string sampleShaWin = "92e0aafaf19a3e12b1300957ed917dde2176ac0f114c52303d8d1b8b80c002d9";
        string sampleJson = $$"""
        {
          "tag_name": "v1.4.0",
          "name": "VideoTexter v1.4.0",
          "body": "- `VideoTexter_Standalone_win-x64.zip`: `{{sampleShaWin}}`",
          "html_url": "https://github.com/frod2793/VideoToTexter/releases/tag/v1.4.0",
          "prerelease": false,
          "draft": false,
          "assets": [
            {
              "name": "VideoTexter_Standalone_osx-arm64.zip",
              "browser_download_url": "https://example.test/osx.zip",
              "size": 1000,
              "digest": "sha256:{{sampleShaMac}}"
            },
            {
              "name": "VideoTexter_Standalone_win-x64.zip",
              "browser_download_url": "https://example.test/win.zip",
              "size": 2000,
              "digest": null
            }
          ]
        }
        """;

        GitHubReleaseInfo info = GitHubUpdateService.ParseReleaseJson(sampleJson);
        Assert(info.TagName == "v1.4.0" && info.Assets.Count == 2, "Release JSON 파싱 실패");

        GitHubReleaseAsset? macAsset = GitHubUpdateService.SelectAssetForPlatform(info.Assets, isMacOS: true, isWindows: false);
        GitHubReleaseAsset? winAsset = GitHubUpdateService.SelectAssetForPlatform(info.Assets, isMacOS: false, isWindows: true);
        Assert(macAsset?.Name == "VideoTexter_Standalone_osx-arm64.zip", "macOS 에셋 선택 실패");
        Assert(winAsset?.Name == "VideoTexter_Standalone_win-x64.zip", "Windows 에셋 선택 실패");

        string? macSha = GitHubUpdateService.ExtractExpectedSha256(macAsset, info.Body);
        string? winSha = GitHubUpdateService.ExtractExpectedSha256(winAsset, info.Body);
        Assert(macSha == sampleShaMac, $"macOS digest SHA 추출 실패: {macSha}");
        Assert(winSha == sampleShaWin, $"Windows 본문 SHA 폴백 추출 실패: {winSha}");
        return Task.CompletedTask;
    }

    internal static async Task CheckUpdateDownloadAndVerificationAsync()
    {
        string tempDir = CreateTempDir();
        try
        {
            // 1. 유효한 macOS 업데이트 ZIP 생성
            string validZip = Path.Combine(tempDir, "valid_osx.zip");
            using (var archive = ZipFile.Open(validZip, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("VideoTexter.app/Contents/MacOS/VideoToText.Avalonia");
                using var writer = new StreamWriter(entry.Open());
                await writer.WriteAsync("fake-elf-macho");
            }
            byte[] validBytes = File.ReadAllBytes(validZip);
            string validSha = Convert.ToHexString(SHA256.HashData(validBytes)).ToLowerInvariant();

            // 2. 실행 파일이 누락된 손상/불완전 ZIP 생성
            string badZip = Path.Combine(tempDir, "bad_structure.zip");
            using (var archive = ZipFile.Open(badZip, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("readme.txt");
                using var writer = new StreamWriter(entry.Open());
                await writer.WriteAsync("no-executable");
            }
            byte[] badZipBytes = File.ReadAllBytes(badZip);
            string badZipSha = Convert.ToHexString(SHA256.HashData(badZipBytes)).ToLowerInvariant();

            var tcpListener = new TcpListener(IPAddress.Loopback, 0);
            tcpListener.Start();
            int port = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
            string prefix = $"http://127.0.0.1:{port}/";
            using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));

            Task serverTask = Task.Run(async () =>
            {
                for (int i = 0; i < 3; i++)
                {
                    using TcpClient client = await tcpListener.AcceptTcpClientAsync(serverCts.Token);
                    client.NoDelay = true;
                    using NetworkStream stream = client.GetStream();
                    string requestPath = await ReadHttpRequestPathAsync(stream, serverCts.Token);
                    byte[] payload = requestPath == "/badzip" ? badZipBytes : validBytes;
                    byte[] header = Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 200 OK\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(header, serverCts.Token);
                    await stream.WriteAsync(payload, serverCts.Token);
                    await stream.FlushAsync(serverCts.Token);
                    client.Client.Shutdown(SocketShutdown.Send);
                }
            }, serverCts.Token);

            try
            {
                using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

                // 1) 정상 다운로드 + SHA-256 + 구조 검증 통과
                string destOk = Path.Combine(tempDir, "downloaded_ok.zip");
                await GitHubUpdateService.DownloadAndVerifyUpdateAsync(
                    httpClient, prefix + "ok", destOk, validSha, isMacOS: true, isWindows: false);
                Assert(File.Exists(destOk) && !File.Exists(destOk + ".part"), "정상 업데이트 ZIP 저장/정리 실패");

                // 2) SHA-256 불일치 시 실패 및 .part 정리
                string destBadSha = Path.Combine(tempDir, "downloaded_badsha.zip");
                bool shaFailed = false;
                try
                {
                    await GitHubUpdateService.DownloadAndVerifyUpdateAsync(
                        httpClient, prefix + "badsha", destBadSha, new string('0', 64), isMacOS: true, isWindows: false);
                }
                catch (InvalidDataException)
                {
                    shaFailed = true;
                }
                Assert(shaFailed && !File.Exists(destBadSha) && !File.Exists(destBadSha + ".part"), "SHA-256 불일치 정리 실패");

                // 3) ZIP 내부 실행 파일 누락 시 실패 및 .part 정리
                string destBadZip = Path.Combine(tempDir, "downloaded_badzip.zip");
                bool structFailed = false;
                try
                {
                    await GitHubUpdateService.DownloadAndVerifyUpdateAsync(
                        httpClient, prefix + "badzip", destBadZip, badZipSha, isMacOS: true, isWindows: false);
                }
                catch (InvalidDataException)
                {
                    structFailed = true;
                }
                Assert(structFailed && !File.Exists(destBadZip) && !File.Exists(destBadZip + ".part"), "ZIP 구조 검증 실패 정리 실패");

                await serverTask.WaitAsync(TimeSpan.FromSeconds(15));
            }
            finally
            {
                tcpListener.Stop();
            }
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    internal static Task CheckInstallTargetAndScriptsAsync()
    {
        string tempDir = CreateTempDir();
        try
        {
            InstallTarget macBundle = GitHubUpdateService.TryResolveInstallTarget(
                "/Applications/VideoTexter.app/Contents/MacOS/", isMacOS: true, isWindows: false);
            Assert(macBundle.CanApplyInPlace && macBundle.IsMacOsAppBundle && macBundle.TargetPath == "/Applications/VideoTexter.app",
                $"macOS 번들 경로 판별 실패: {macBundle}");

            InstallTarget macDev = GitHubUpdateService.TryResolveInstallTarget(
                "/Users/dev/VideoToText.Avalonia/bin/Debug/net8.0/", isMacOS: true, isWindows: false);
            Assert(!macDev.CanApplyInPlace, "macOS 개발 경로가 자동 교체 대상으로 판별됨");

            string winBundleDir = Path.Combine(tempDir, "WinApp");
            Directory.CreateDirectory(winBundleDir);
            File.WriteAllText(Path.Combine(winBundleDir, "VideoToText.Avalonia.exe"), "mz");
            InstallTarget winBundle = GitHubUpdateService.TryResolveInstallTarget(winBundleDir, isMacOS: false, isWindows: true);
            Assert(winBundle.CanApplyInPlace && !winBundle.IsMacOsAppBundle, "Windows 배포 경로 판별 실패");

            string macScript = GitHubUpdateService.BuildMacOsUpdateScript(12345, "/tmp/up.zip", "/Applications/VideoTexter.app");
            Assert(macScript.Contains("PARENT_PID=12345", StringComparison.Ordinal) &&
                   macScript.Contains("xattr -dr com.apple.quarantine", StringComparison.Ordinal) &&
                   macScript.Contains("open \"$TARGET_APP\"", StringComparison.Ordinal),
                "macOS 업데이터 스크립트 필수 명령 누락");

            string winScript = GitHubUpdateService.BuildWindowsUpdateScript(12345, @"C:\temp\up.zip", @"C:\Apps\VideoTexter");
            Assert(winScript.Contains("PARENT_PID=12345", StringComparison.Ordinal) &&
                   winScript.Contains("Expand-Archive", StringComparison.Ordinal) &&
                   winScript.Contains("robocopy", StringComparison.Ordinal) &&
                   winScript.Contains("/XF unins*.exe unins*.dat Uninstall.exe", StringComparison.Ordinal) &&
                   winScript.Contains("/XD Models", StringComparison.Ordinal),
                "Windows 업데이터 스크립트 필수 명령 또는 언인스톨러/모델 보존 옵션 누락");

            string settingsPath = Path.Combine(tempDir, "settings.json");
            UserSettingsService.Save(new UserSettings { AutoCheckUpdates = false }, settingsPath);
            UserSettings loaded = UserSettingsService.Load(settingsPath);
            Assert(!loaded.AutoCheckUpdates, "AutoCheckUpdates 설정 저장/로드 실패");

            return Task.CompletedTask;
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    internal static Task CheckAppIconAssetsAndBundleConfigAsync()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string assetsDir = Path.Combine(repoRoot, "VideoToText.Avalonia", "Assets");

        string icnsPath = Path.Combine(assetsDir, "AppIcon.icns");
        string icoPath = Path.Combine(assetsDir, "AppIcon.ico");
        string pngPath = Path.Combine(assetsDir, "AppIcon.png");

        Assert(File.Exists(icnsPath) && new FileInfo(icnsPath).Length > 0, $"macOS 아이콘 파일 누락: {icnsPath}");
        Assert(File.Exists(icoPath) && new FileInfo(icoPath).Length > 0, $"Windows 아이콘 파일 누락: {icoPath}");
        Assert(File.Exists(pngPath) && new FileInfo(pngPath).Length > 0, $"UI 아이콘 파일 누락: {pngPath}");

        byte[] icnsBytes = File.ReadAllBytes(icnsPath);
        Assert(icnsBytes.Length >= 4 && icnsBytes[0] == 0x69 && icnsBytes[1] == 0x63 && icnsBytes[2] == 0x6E && icnsBytes[3] == 0x73,
            "AppIcon.icns 파일 헤더(icns) 검증 실패");

        byte[] icoBytes = File.ReadAllBytes(icoPath);
        Assert(icoBytes.Length >= 4 && icoBytes[0] == 0x00 && icoBytes[1] == 0x00 && icoBytes[2] == 0x01 && icoBytes[3] == 0x00,
            "AppIcon.ico 파일 헤더(ICO) 검증 실패");

        byte[] pngBytes = File.ReadAllBytes(pngPath);
        Assert(pngBytes.Length >= 4 && pngBytes[0] == 0x89 && pngBytes[1] == 0x50 && pngBytes[2] == 0x4E && pngBytes[3] == 0x47,
            "AppIcon.png 파일 헤더(PNG) 검증 실패");

        string csproj = File.ReadAllText(Path.Combine(repoRoot, "VideoToText.Avalonia", "VideoToText.Avalonia.csproj"));
        Assert(csproj.Contains("<ApplicationIcon>", StringComparison.Ordinal) && csproj.Contains("AppIcon.ico", StringComparison.Ordinal),
            "VideoToText.Avalonia.csproj ApplicationIcon 설정 누락");

        string axaml = File.ReadAllText(Path.Combine(repoRoot, "VideoToText.Avalonia", "Views", "MainWindow.axaml"));
        Assert(axaml.Contains("Icon=\"avares://VideoToText.Avalonia/Assets/AppIcon.ico\"", StringComparison.Ordinal),
            "MainWindow.axaml 창 Icon 속성 누락");
        Assert(axaml.Contains("avares://VideoToText.Avalonia/Assets/AppIcon.png", StringComparison.Ordinal),
            "MainWindow.axaml 헤더 AppIcon.png 참조 누락");

        string buildMacos = File.ReadAllText(Path.Combine(repoRoot, "build_macos.sh"));
        Assert(buildMacos.Contains("CFBundleIconFile", StringComparison.Ordinal) && buildMacos.Contains("AppIcon.icns", StringComparison.Ordinal),
            "build_macos.sh AppIcon.icns 번들링 설정 누락");

        return Task.CompletedTask;
    }

    internal static Task CheckPackagingAndReleaseWorkflowAsync()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

        string buildMacos = File.ReadAllText(Path.Combine(repoRoot, "build_macos.sh"));
        Assert((buildMacos.Contains("VideoTexter_Standalone_osx-arm64.dmg", StringComparison.Ordinal) ||
                buildMacos.Contains("${APP_NAME}_Standalone_osx-arm64.dmg", StringComparison.Ordinal)) &&
               buildMacos.Contains("hdiutil create", StringComparison.Ordinal) &&
               buildMacos.Contains("hdiutil verify", StringComparison.Ordinal) &&
               buildMacos.Contains("/Applications", StringComparison.Ordinal),
            "build_macos.sh macOS DMG 패키징·검증 설정 누락");

        string issPath = Path.Combine(repoRoot, "installer", "windows", "VideoTexter.iss");
        Assert(File.Exists(issPath), $"Windows Inno Setup 스크립트 누락: {issPath}");
        string issText = File.ReadAllText(issPath);
        Assert(issText.Contains("AppIcon.ico", StringComparison.Ordinal) &&
               issText.Contains("VideoTexter_Setup_win-x64", StringComparison.Ordinal) &&
               issText.Contains("PrivilegesRequired=lowest", StringComparison.Ordinal),
            "VideoTexter.iss 필수 설치 설정 누락");

        string workflowPath = Path.Combine(repoRoot, ".github", "workflows", "release.yml");
        Assert(File.Exists(workflowPath), $"GitHub Actions 릴리즈 워크플로 누락: {workflowPath}");
        string workflowText = File.ReadAllText(workflowPath);
        Assert(workflowText.Contains("build-macos", StringComparison.Ordinal) &&
               workflowText.Contains("build-windows", StringComparison.Ordinal) &&
               workflowText.Contains("publish-release", StringComparison.Ordinal) &&
               workflowText.Contains("VideoTexter_Standalone_osx-arm64.dmg", StringComparison.Ordinal) &&
               workflowText.Contains("VideoTexter_Setup_win-x64.exe", StringComparison.Ordinal),
            "release.yml 필수 잡 또는 산출물 설정 누락");

        return Task.CompletedTask;
    }

    internal static async Task<string> ReadHttpRequestPathAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[4096];
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), cancellationToken);
            if (read == 0) break;
            totalRead += read;
            string current = Encoding.ASCII.GetString(buffer, 0, totalRead);
            int headerEnd = current.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (headerEnd >= 0)
            {
                int firstLineEnd = current.IndexOf("\r\n", StringComparison.Ordinal);
                string requestLine = firstLineEnd > 0 ? current.Substring(0, firstLineEnd) : current;
                string[] parts = requestLine.Split(' ');
                return parts.Length >= 2 ? parts[1] : "/";
            }
        }
        return "/";
    }

    private static void WriteMinimalWavFile(string path)
    {
        // 16kHz mono 16-bit PCM WAV (0.1초 무음 = 3200 bytes)
        const int dataSize = 3200;
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + dataSize);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // mono
        bw.Write(16000);
        bw.Write(32000);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        bw.Write(dataSize);
        bw.Write(new byte[dataSize]);
    }

    private static async Task GenerateSilentWavAsync(string ffmpegPath, string outputPath)
    {
        var startInfo = new ProcessStartInfo(ffmpegPath)
        {
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("lavfi");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add("anullsrc=r=16000:cl=mono");
        startInfo.ArgumentList.Add("-t");
        startInfo.ArgumentList.Add("0.2");
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add(outputPath);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("FFmpeg 실행 실패");
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException("무음 WAV 생성 실패");
    }

    private static string CreateTempDir()
    {
        string path = Path.Combine(Path.GetTempPath(), "VideoToTexterChecks", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void CleanupDir(string dir)
    {
        if (Directory.Exists(dir))
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new AssertException(message);
    }
}
