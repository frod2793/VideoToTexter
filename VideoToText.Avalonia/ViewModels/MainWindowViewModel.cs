using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VideoToText.Avalonia.Services;
using VideoToText.Core;
using VideoToText.Infrastructure;
using VideoToTextAppCore = VideoToText.Application.VideoToTextApp;
using JobQueueManagerCore = VideoToText.Application.JobQueueManager;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("VideoToText.Checks")]

namespace VideoToText.Avalonia.ViewModels;

public sealed record LanguageOption(string Code, string DisplayName);

public sealed record ConflictPolicyOption(ExportConflictPolicy Policy, string DisplayName);

public partial class MainWindowViewModel : ViewModelBase
{
    public static IReadOnlyList<string> SupportedMediaPatterns { get; } = new[]
    {
        "*.mp4", "*.mkv", "*.mov", "*.avi", "*.webm",
        "*.mp3", "*.m4a", "*.wav", "*.flac", "*.ogg", "*.aac"
    };

    internal static bool IsSupportedMediaPath(string path)
    {
        string extension = Path.GetExtension(path);
        return SupportedMediaPatterns.Any(pattern =>
            string.Equals(extension, pattern.Substring(1), StringComparison.OrdinalIgnoreCase));
    }

    internal static string GetPrimaryModelsDirectory() => ModelStorageService.GetPrimaryModelsDirectory();

    internal static string GetLegacyModelsDirectory() => ModelStorageService.GetLegacyModelsDirectory();

    internal static string? ResolveModelPath(string fileName, string? primaryDir = null, string? legacyDir = null)
        => ModelStorageService.ResolveModelPath(fileName, primaryDir, legacyDir);

    internal static Task DownloadModelFileAsync(
        HttpClient httpClient,
        string url,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
        => ModelStorageService.DownloadModelFileAsync(httpClient, url, destinationPath, progress, cancellationToken);

    internal static string? ValidatePendingJobModels(
        IEnumerable<TranscriptionJobDTO> jobs,
        Func<string, string?> modelPathResolver)
    {
        var pendingJobs = jobs.Where(j => j.Status == JobStatus.Pending || j.Status == JobStatus.Scheduled).ToList();
        if (pendingJobs.Count == 0)
        {
            return "실행 대기 중인 작업이 없습니다.";
        }

        foreach (var job in pendingJobs)
        {
            if (string.IsNullOrWhiteSpace(job.ModelName))
            {
                return $"작업 '{Path.GetFileName(job.VideoPath)}'에 모델이 지정되지 않았습니다.";
            }

            string? resolved = modelPathResolver(job.ModelName);
            if (string.IsNullOrEmpty(resolved) || !File.Exists(resolved))
            {
                return $"오류: 작업 '{Path.GetFileName(job.VideoPath)}'의 모델({job.ModelName})을 찾을 수 없습니다.";
            }
        }

        return null;
    }

    private readonly IJobQueueManager m_queueManager;
    private WhisperTranscriptionService? m_cachedSttService;
    private VideoToTextAppCore? m_cachedApp;
    private string? m_lastAppCacheKey;
    private FFmpegMicrophoneRecorder? m_microphoneRecorder;
    private DispatcherTimer? m_recordingTimer;
    private DateTime m_recordingStartedAt;
    private DateTime? m_queueStartTime;
    private CancellationTokenSource? m_downloadCts;
    private CancellationTokenSource? m_updateCts;
    private UpdateCheckResult? m_latestUpdateResult;
    private readonly bool m_isInitialized;
    private double m_windowWidth = 1120;
    private double m_windowHeight = 780;

    public Action? RequestAppShutdown { get; set; }

    [ObservableProperty]
    private string m_videoPath = string.Empty;

    [ObservableProperty]
    private string m_outputPath = string.Empty;

    [ObservableProperty]
    private string m_status = "준비됨";

    [ObservableProperty]
    private double m_progress;

    [ObservableProperty]
    private double m_totalProgress;

    [ObservableProperty]
    private string m_totalProgressText = string.Empty;

    [ObservableProperty]
    private string m_currentJobProgressText = string.Empty;

    [ObservableProperty]
    private bool m_isProcessing;

    [ObservableProperty]
    private string m_selectedModel = string.Empty;

    [ObservableProperty]
    private string m_estimatedTimeRemaining = string.Empty;

    [ObservableProperty]
    private double m_downloadProgress;

    [ObservableProperty]
    private bool m_isDownloading;

    [ObservableProperty]
    private string? m_selectedLog;

    [ObservableProperty]
    private AudioInputDevice? m_selectedAudioInputDevice;

    [ObservableProperty]
    private bool m_isRecording;

    [ObservableProperty]
    private string m_recordingElapsed = "00:00:00";

    [ObservableProperty]
    private LanguageOption m_selectedLanguageOption;

    [ObservableProperty]
    private bool m_translateToEnglish;

    [ObservableProperty]
    private int m_threadCount = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    [ObservableProperty]
    private bool m_useMetalGpu;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowVadDownloadButton))]
    private bool m_useVad;

    [ObservableProperty]
    private ConflictPolicyOption m_selectedConflictPolicyOption;

    [ObservableProperty]
    private bool m_exportSrt = true;

    [ObservableProperty]
    private bool m_exportTxt = true;

    [ObservableProperty]
    private bool m_exportVtt;

    [ObservableProperty]
    private bool m_exportJson;

    [ObservableProperty]
    private JobViewModel? m_selectedJob;

    [ObservableProperty]
    private string m_transcriptSearchQuery = string.Empty;

    [ObservableProperty]
    private int m_selectedTabIndex;

    [ObservableProperty]
    private bool m_autoCheckUpdates = true;

    [ObservableProperty]
    private bool m_isCheckingUpdate;

    [ObservableProperty]
    private bool m_isUpdateBannerVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyUpdate))]
    private bool m_isDownloadingUpdate;

    [ObservableProperty]
    private double m_updateDownloadProgress;

    [ObservableProperty]
    private string m_updateAvailableVersion = string.Empty;

    [ObservableProperty]
    private string m_updateBannerMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyUpdate))]
    private bool m_hasUpdateAsset;

    public ObservableCollection<string> Logs { get; } = new();
    public ObservableCollection<ModelInfo> AvailableModels { get; } = new();
    public ObservableCollection<AudioInputDevice> AudioInputDevices { get; } = new();
    public ObservableCollection<JobViewModel> Jobs { get; } = new();
    public ObservableCollection<TranscriptSegmentViewModel> FilteredSegments { get; } = new();

    public IReadOnlyList<LanguageOption> LanguageOptions { get; } = new LanguageOption[]
    {
        new("auto", "자동 감지 (Auto)"),
        new("ko", "한국어 (ko)"),
        new("en", "영어 (en)"),
        new("ja", "일본어 (ja)"),
        new("zh", "중국어 (zh)")
    };

    public IReadOnlyList<ConflictPolicyOption> ConflictPolicyOptions { get; } = new ConflictPolicyOption[]
    {
        new(ExportConflictPolicy.FailPreserveExisting, "기존 파일 보존 (실패)"),
        new(ExportConflictPolicy.AutoRename, "자동 번호 붙이기 (_1)"),
        new(ExportConflictPolicy.Overwrite, "덮어쓰기")
    };

    public IReadOnlyList<int> AvailableThreadCounts { get; } = Enumerable.Range(1, Math.Max(1, Environment.ProcessorCount)).ToArray();

    public string CurrentVersion { get; } = GitHubUpdateService.GetCurrentVersion();
    public string CurrentVersionText => $"v{CurrentVersion}";
    public string RecordingButtonText => IsRecording ? "녹음 중지" : "녹음 시작";
    public bool IsMacOS => OperatingSystem.IsMacOS();
    public bool IsVadModelDownloaded => ResolveModelPath(ModelStorageService.VadModelFileName) != null;
    public bool ShowVadDownloadButton => UseVad && !IsVadModelDownloaded;
    public bool IsQueueEmpty => Jobs.Count == 0;
    public bool IsRunningJob => Jobs.Any(j => j.IsRunning);
    public bool CanApplyUpdate => HasUpdateAsset && !IsDownloadingUpdate && !IsProcessing && !IsRecording;
    public bool CanDownloadSelectedModel => !IsDownloading && !(AvailableModels.FirstOrDefault(m => m.FileName == SelectedModel)?.IsDownloaded ?? false);
    public bool CanDeleteSelectedModel => !IsDownloading && !IsProcessing && File.Exists(Path.Combine(GetPrimaryModelsDirectory(), SelectedModel ?? string.Empty));
    public bool HasFilteredSegments => FilteredSegments.Count > 0;

    public double WindowWidth
    {
        get => m_windowWidth;
        set => m_windowWidth = value;
    }

    public double WindowHeight
    {
        get => m_windowHeight;
        set => m_windowHeight = value;
    }

    public MainWindowViewModel()
    {
        m_selectedLanguageOption = LanguageOptions[1]; // ko
        m_selectedConflictPolicyOption = ConflictPolicyOptions[0]; // FailPreserveExisting

        AudioInputDevices.Add(new AudioInputDevice(null, "시스템 기본 마이크"));
        SelectedAudioInputDevice = AudioInputDevices[0];

        string? ffmpegPath = FfmpegLocator.ResolveAndConfigure();
        if (ffmpegPath is not null)
        {
            m_microphoneRecorder = new FFmpegMicrophoneRecorder(ffmpegPath);
        }

        InitializeModels();
        LoadPersistedSettings();
        RefreshAvailableModels();

        m_queueManager = new JobQueueManagerCore(GetOrCreateVideoToTextApp);
        m_queueManager.JobAdded += OnJobAdded;
        m_queueManager.JobRemoved += OnJobRemoved;
        m_queueManager.JobUpdated += OnJobUpdated;
        m_queueManager.JobsReordered += OnJobsReordered;
        m_queueManager.ProcessingStateChanged += OnProcessingStateChanged;
        m_queueManager.SegmentDetected += OnSegmentDetected;

        _ = m_queueManager.StartBackgroundWorkerAsync();
        m_isInitialized = true;
    }

    private void LoadPersistedSettings()
    {
        UserSettings settings = UserSettingsService.Load();
        OutputPath = settings.OutputPath;
        if (!string.IsNullOrWhiteSpace(settings.SelectedModel))
        {
            SelectedModel = settings.SelectedModel;
        }

        SelectedLanguageOption = LanguageOptions.FirstOrDefault(l =>
            string.Equals(l.Code, settings.Language, StringComparison.OrdinalIgnoreCase)) ?? LanguageOptions[1];
        TranslateToEnglish = settings.TranslateToEnglish;
        ThreadCount = AvailableThreadCounts.Contains(settings.ThreadCount)
            ? settings.ThreadCount
            : Math.Clamp(Environment.ProcessorCount / 2, 1, Math.Max(1, Environment.ProcessorCount));
        UseMetalGpu = settings.UseMetalGpu;
        UseVad = settings.UseVad;
        SelectedConflictPolicyOption = ConflictPolicyOptions.FirstOrDefault(c => c.Policy == settings.ConflictPolicy)
            ?? ConflictPolicyOptions[0];
        ExportSrt = settings.ExportSrt;
        ExportTxt = settings.ExportTxt;
        ExportVtt = settings.ExportVtt;
        ExportJson = settings.ExportJson;
        m_windowWidth = settings.WindowWidth >= 980 ? settings.WindowWidth : 1120;
        m_windowHeight = settings.WindowHeight >= 700 ? settings.WindowHeight : 780;
        AutoCheckUpdates = settings.AutoCheckUpdates;
    }

    private void SaveCurrentSettings()
    {
        if (!m_isInitialized) return;
        try
        {
            UserSettingsService.Save(new UserSettings
            {
                OutputPath = OutputPath,
                SelectedModel = SelectedModel,
                Language = SelectedLanguageOption.Code,
                TranslateToEnglish = TranslateToEnglish,
                ThreadCount = ThreadCount,
                UseMetalGpu = UseMetalGpu,
                UseVad = UseVad,
                ConflictPolicy = SelectedConflictPolicyOption.Policy,
                ExportSrt = ExportSrt,
                ExportTxt = ExportTxt,
                ExportVtt = ExportVtt,
                ExportJson = ExportJson,
                SelectedAudioInputDeviceName = SelectedAudioInputDevice?.Name ?? string.Empty,
                WindowWidth = m_windowWidth,
                WindowHeight = m_windowHeight,
                AutoCheckUpdates = AutoCheckUpdates
            });
        }
        catch
        {
            // 설정 저장 실패는 앱 동작을 중단시키지 않습니다.
        }
    }

    private VideoToTextAppCore GetOrCreateVideoToTextApp(TranscriptionJobDTO job)
    {
        string modelName = !string.IsNullOrEmpty(job.ModelName) ? job.ModelName : SelectedModel;
        string? modelPath = ResolveModelPath(modelName);
        if (modelPath == null || !File.Exists(modelPath))
        {
            throw new FileNotFoundException("모델 파일이 없습니다: " + modelName);
        }

        Environment.SetEnvironmentVariable("GGML_METAL", job.UseMetalGpu ? "1" : "0");

        var exporters = BuildExportersForJob(job);
        string? vadPath = job.UseVad
            ? (!string.IsNullOrWhiteSpace(job.VadModelPath) ? job.VadModelPath : ResolveModelPath(ModelStorageService.VadModelFileName))
            : null;
        string cacheKey = $"{modelPath}|{job.Language}|{job.TranslateToEnglish}|{job.ThreadCount}|{job.UseMetalGpu}|{job.UseVad}|{vadPath}|{job.ExportSrt}|{job.ExportTxt}|{job.ExportVtt}|{job.ExportJson}";

        if (m_cachedSttService == null || m_cachedApp == null || m_lastAppCacheKey != cacheKey)
        {
            m_cachedSttService?.Dispose();
            m_cachedSttService = new WhisperTranscriptionService(
                modelPath,
                language: job.Language,
                translateToEnglish: job.TranslateToEnglish,
                threadCount: job.ThreadCount,
                useVad: job.UseVad,
                vadModelPath: vadPath);
            var audioExtractor = new FFmpegAudioExtractor();
            m_cachedApp = new VideoToTextAppCore(audioExtractor, m_cachedSttService, exporters);
            m_lastAppCacheKey = cacheKey;
        }

        return m_cachedApp;
    }

    private static List<ISubtitleExportService> BuildExportersForJob(TranscriptionJobDTO job)
    {
        var exporters = new List<ISubtitleExportService>();
        if (job.ExportSrt) exporters.Add(new SrtSubtitleExporter());
        if (job.ExportTxt) exporters.Add(new PlainTextExporter());
        if (job.ExportVtt) exporters.Add(new VttSubtitleExporter());
        if (job.ExportJson) exporters.Add(new JsonSubtitleExporter());

        if (exporters.Count == 0)
        {
            exporters.Add(new SrtSubtitleExporter());
            exporters.Add(new PlainTextExporter());
        }

        return exporters;
    }

    private void InitializeModels()
    {
        foreach (var entry in ModelStorageService.Catalog)
        {
            AvailableModels.Add(new ModelInfo
            {
                Name = entry.Name,
                FileName = entry.FileName,
                ApproxSizeText = entry.ApproxSizeText
            });
        }
    }

    internal void RefreshAvailableModels(string? primaryDir = null, string? legacyDir = null)
    {
        var catalogFileNames = new HashSet<string>(ModelStorageService.Catalog.Select(c => c.FileName), StringComparer.OrdinalIgnoreCase);

        for (int i = AvailableModels.Count - 1; i >= 0; i--)
        {
            if (!catalogFileNames.Contains(AvailableModels[i].FileName))
            {
                AvailableModels.RemoveAt(i);
            }
        }

        foreach (var custom in ModelStorageService.DiscoverCustomModels(primaryDir, legacyDir))
        {
            AvailableModels.Add(new ModelInfo
            {
                Name = custom.Name,
                FileName = custom.FileName,
                ApproxSizeText = custom.ApproxSizeText
            });
        }

        foreach (var model in AvailableModels)
        {
            string? fullPath = ResolveModelPath(model.FileName, primaryDir, legacyDir);
            model.IsDownloaded = fullPath != null;
        }

        bool isCurrentSelectedValid = !string.IsNullOrWhiteSpace(SelectedModel) && ResolveModelPath(SelectedModel, primaryDir, legacyDir) != null;

        if (isCurrentSelectedValid)
        {
            Status = "준비됨";
        }
        else
        {
            var firstDownloaded = AvailableModels.FirstOrDefault(m => m.IsDownloaded);
            if (firstDownloaded != null)
            {
                SelectedModel = firstDownloaded.FileName;
                Status = "준비됨";
            }
            else
            {
                if (string.IsNullOrWhiteSpace(SelectedModel) && AvailableModels.Count > 0)
                {
                    SelectedModel = AvailableModels[0].FileName;
                }
                Status = "사용 가능한 모델이 없습니다. [모델 다운로드] 버튼을 눌러주세요.";
            }
        }

        OnPropertyChanged(nameof(CanDownloadSelectedModel));
        OnPropertyChanged(nameof(CanDeleteSelectedModel));
        OnPropertyChanged(nameof(IsVadModelDownloaded));
        OnPropertyChanged(nameof(ShowVadDownloadButton));
    }

    // --- 큐 매니저 이벤트 핸들러 (UI 동기화) ---
    private void OnJobAdded(TranscriptionJobDTO dto)
    {
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            var vm = new JobViewModel(dto);
            Jobs.Add(vm);
            if (SelectedJob == null)
            {
                SelectedJob = vm;
            }
            OnPropertyChanged(nameof(IsQueueEmpty));
            OnPropertyChanged(nameof(IsRunningJob));
            RefreshOverallProgress();
        });
    }

    private void OnJobRemoved(TranscriptionJobDTO dto)
    {
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            var vm = Jobs.FirstOrDefault(j => j.Id == dto.Id);
            if (vm != null)
            {
                bool wasSelected = ReferenceEquals(SelectedJob, vm);
                Jobs.Remove(vm);
                if (wasSelected)
                {
                    SelectedJob = Jobs.FirstOrDefault();
                }
            }
            OnPropertyChanged(nameof(IsQueueEmpty));
            OnPropertyChanged(nameof(IsRunningJob));
            RefreshOverallProgress();
        });
    }

    private void OnJobsReordered()
    {
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            Guid? selectedId = SelectedJob?.Id;
            var currentById = Jobs.ToDictionary(j => j.Id);
            var orderedDtos = m_queueManager.Jobs;

            Jobs.Clear();
            foreach (var dto in orderedDtos)
            {
                if (currentById.TryGetValue(dto.Id, out var existingVm))
                {
                    Jobs.Add(existingVm);
                }
                else
                {
                    Jobs.Add(new JobViewModel(dto));
                }
            }

            if (selectedId.HasValue)
            {
                SelectedJob = Jobs.FirstOrDefault(j => j.Id == selectedId.Value);
            }
        });
    }

    private void AddLog(string log)
    {
        while (Logs.Count >= 100)
        {
            Logs.RemoveAt(0);
        }
        Logs.Add($"[{DateTime.Now:HH:mm:ss}] {log}");
    }

    private void RefreshOverallProgress(TranscriptionJobDTO? runningDto = null, JobViewModel? runningVm = null)
    {
        int totalJobs = Jobs.Count;
        if (totalJobs == 0)
        {
            Status = "대기열이 비어 있습니다.";
            TotalProgress = 0;
            Progress = 0;
            TotalProgressText = string.Empty;
            CurrentJobProgressText = string.Empty;
            EstimatedTimeRemaining = string.Empty;
            m_queueStartTime = null;
            return;
        }

        int completedCount = Jobs.Count(j => j.IsCompleted);
        int failedCount = Jobs.Count(j => j.IsFailed);
        int cancelledCount = Jobs.Count(j => j.IsCancelled);
        int processedCount = completedCount + failedCount + cancelledCount;
        double currentJobProg = runningVm != null && runningVm.IsRunning && runningDto != null ? runningDto.Progress : 0;

        TotalProgress = ((processedCount * 100.0) + currentJobProg) / totalJobs;
        TotalProgressText = $"완료: {completedCount}건, 실패: {failedCount}건, 취소: {cancelledCount}건 / 전체: {totalJobs}건 ({TotalProgress:F1}%)";

        if (runningDto != null && runningVm != null && runningDto.Status == JobStatus.Running)
        {
            Status = $"처리 중: {runningVm.FileName}";
            Progress = runningDto.Progress;
            CurrentJobProgressText = $"현재 파일: {Progress:F1}%";

            if (m_queueStartTime.HasValue)
            {
                var elapsed = DateTime.Now - m_queueStartTime.Value;
                double currentItemsProcessed = processedCount + (currentJobProg / 100.0);

                if (currentItemsProcessed > 0 && elapsed.TotalSeconds > 10)
                {
                    double avgSecondsPerItem = elapsed.TotalSeconds / currentItemsProcessed;
                    double remainingItems = totalJobs - currentItemsProcessed;
                    double remainingTotalSec = remainingItems * avgSecondsPerItem;
                    double remainingCurrentItemSec = avgSecondsPerItem * (1.0 - (currentJobProg / 100.0));

                    EstimatedTimeRemaining = $"전체 예상 {TimeSpan.FromSeconds(Math.Max(0, remainingTotalSec)):hh\\:mm\\:ss} · 현재 예상 {TimeSpan.FromSeconds(Math.Max(0, remainingCurrentItemSec)):hh\\:mm\\:ss}";
                }
                else
                {
                    EstimatedTimeRemaining = "남은 시간 계산 중...";
                }
            }
        }
        else if (processedCount == totalJobs)
        {
            Status = (failedCount > 0 || cancelledCount > 0)
                ? $"작업 완료 (성공: {completedCount}건, 실패: {failedCount}건, 취소: {cancelledCount}건)"
                : "모든 작업 완료!";
            Progress = 100;
            TotalProgress = 100;
            CurrentJobProgressText = "100%";
            EstimatedTimeRemaining = "완료";
            m_queueStartTime = null;
        }
    }

    private void OnJobUpdated(TranscriptionJobDTO dto)
    {
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            var vm = Jobs.FirstOrDefault(j => j.Id == dto.Id);
            if (vm != null)
            {
                vm.UpdateFromDto();
                OnPropertyChanged(nameof(IsRunningJob));
                RefreshOverallProgress(dto, vm);
            }
        });
    }

    private void OnSegmentDetected(TranscriptionJobDTO job, TranscriptionResultDTO result)
    {
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            var vm = Jobs.FirstOrDefault(j => j.Id == job.Id);
            if (vm != null)
            {
                var segVm = new TranscriptSegmentViewModel(result);
                vm.Segments.Add(segVm);
                if (ReferenceEquals(SelectedJob, vm) && MatchesTranscriptFilter(segVm))
                {
                    FilteredSegments.Add(segVm);
                    OnPropertyChanged(nameof(HasFilteredSegments));
                }
            }

            string timestamp = result.Start.ToString(@"hh\:mm\:ss");
            AddLog($"[{timestamp}] {result.Text}");
        });
    }

    private void OnProcessingStateChanged(bool isRunning)
    {
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsProcessing = isRunning;
            OnPropertyChanged(nameof(CanDeleteSelectedModel));
            OnPropertyChanged(nameof(IsRunningJob));
            OnPropertyChanged(nameof(CanApplyUpdate));
            if (isRunning)
            {
                if (!m_queueStartTime.HasValue) m_queueStartTime = DateTime.Now;
                AddLog("대기열 작업을 진행합니다.");
            }
            else
            {
                AddLog("대기열 작업이 대기(일시정지) 상태입니다.");
            }
        });
    }

    private bool MatchesTranscriptFilter(TranscriptSegmentViewModel segment)
    {
        if (string.IsNullOrWhiteSpace(TranscriptSearchQuery)) return true;
        return segment.Text.Contains(TranscriptSearchQuery, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshFilteredSegments()
    {
        FilteredSegments.Clear();
        if (SelectedJob != null)
        {
            foreach (var segment in SelectedJob.Segments)
            {
                if (MatchesTranscriptFilter(segment))
                {
                    FilteredSegments.Add(segment);
                }
            }
        }
        OnPropertyChanged(nameof(HasFilteredSegments));
    }

    partial void OnSelectedJobChanged(JobViewModel? value) => RefreshFilteredSegments();
    partial void OnTranscriptSearchQueryChanged(string value) => RefreshFilteredSegments();
    partial void OnSelectedModelChanged(string value)
    {
        OnPropertyChanged(nameof(CanDownloadSelectedModel));
        OnPropertyChanged(nameof(CanDeleteSelectedModel));
        SaveCurrentSettings();
    }
    partial void OnIsDownloadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanDownloadSelectedModel));
        OnPropertyChanged(nameof(CanDeleteSelectedModel));
    }
    partial void OnOutputPathChanged(string value) => SaveCurrentSettings();
    partial void OnSelectedLanguageOptionChanged(LanguageOption value) => SaveCurrentSettings();
    partial void OnTranslateToEnglishChanged(bool value) => SaveCurrentSettings();
    partial void OnThreadCountChanged(int value) => SaveCurrentSettings();
    partial void OnUseMetalGpuChanged(bool value) => SaveCurrentSettings();
    partial void OnUseVadChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowVadDownloadButton));
        SaveCurrentSettings();
    }
    partial void OnSelectedConflictPolicyOptionChanged(ConflictPolicyOption value) => SaveCurrentSettings();
    partial void OnExportSrtChanged(bool value) => SaveCurrentSettings();
    partial void OnExportTxtChanged(bool value) => SaveCurrentSettings();
    partial void OnExportVttChanged(bool value) => SaveCurrentSettings();
    partial void OnExportJsonChanged(bool value) => SaveCurrentSettings();
    partial void OnIsRecordingChanged(bool value)
    {
        OnPropertyChanged(nameof(RecordingButtonText));
        OnPropertyChanged(nameof(CanApplyUpdate));
    }
    partial void OnAutoCheckUpdatesChanged(bool value) => SaveCurrentSettings();

    public int AddPathsToQueue(IEnumerable<string> paths)
    {
        int addedCount = 0;
        var expandedFiles = new List<string>();

        foreach (string rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) continue;

            if (Directory.Exists(rawPath))
            {
                foreach (string file in Directory.EnumerateFiles(rawPath, "*.*", SearchOption.AllDirectories))
                {
                    if (IsSupportedMediaPath(file))
                    {
                        expandedFiles.Add(file);
                    }
                }
            }
            else if (File.Exists(rawPath))
            {
                expandedFiles.Add(rawPath);
            }
        }

        foreach (string filePath in expandedFiles.Distinct(StringComparer.Ordinal))
        {
            int beforeCount = m_queueManager.Jobs.Count;
            AddFileToQueue(filePath);
            if (m_queueManager.Jobs.Count > beforeCount)
            {
                addedCount++;
            }
        }

        if (addedCount > 0)
        {
            Status = $"{addedCount}개의 파일이 대기열에 추가되었습니다.";
        }
        return addedCount;
    }

    public void AddFileToQueue(string path)
    {
        if (!IsSupportedMediaPath(path))
        {
            Status = $"지원하지 않는 미디어 형식입니다: {Path.GetFileName(path)}";
            return;
        }

        if (m_queueManager.Jobs.Any(j => j.VideoPath == path)) return;

        bool anyExport = ExportSrt || ExportTxt || ExportVtt || ExportJson;
        var jobDto = new TranscriptionJobDTO
        {
            VideoPath = path,
            OutputPath = OutputPath,
            ModelName = SelectedModel,
            Language = SelectedLanguageOption.Code,
            TranslateToEnglish = TranslateToEnglish,
            ThreadCount = ThreadCount,
            UseMetalGpu = UseMetalGpu,
            UseVad = UseVad,
            VadModelPath = UseVad ? ResolveModelPath(ModelStorageService.VadModelFileName) : null,
            ConflictPolicy = SelectedConflictPolicyOption.Policy,
            ExportSrt = anyExport ? ExportSrt : true,
            ExportTxt = anyExport ? ExportTxt : true,
            ExportVtt = ExportVtt,
            ExportJson = ExportJson,
            StatusMessage = "대기열 추가됨"
        };
        m_queueManager.AddJob(jobDto);
    }

    internal void AddCompletedRecordingToQueue(string path)
    {
        if (!m_queueManager.Jobs.Any(job => job.Status == JobStatus.Running))
        {
            m_queueManager.PauseProcessing();
        }
        AddFileToQueue(path);
    }

    [RelayCommand]
    private async Task RefreshAudioInputDevicesAsync()
    {
        if (m_microphoneRecorder is null)
        {
            Status = "[녹음 오류] FFmpeg를 찾을 수 없습니다.";
            return;
        }

        try
        {
            int? selectedIndex = SelectedAudioInputDevice?.Index;
            IReadOnlyList<AudioInputDevice> devices = await m_microphoneRecorder.ListAudioInputDevicesAsync();
            AudioInputDevices.Clear();
            foreach (AudioInputDevice device in devices) AudioInputDevices.Add(device);
            SelectedAudioInputDevice = AudioInputDevices.FirstOrDefault(device => device.Index == selectedIndex) ?? AudioInputDevices[0];
            Status = "오디오 입력 장치를 새로고침했습니다.";
        }
        catch (Exception exception)
        {
            Status = $"[녹음 오류] {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task ToggleRecordingAsync()
    {
        if (IsRecording)
        {
            await StopRecordingAsync();
            return;
        }

        if (m_microphoneRecorder is null)
        {
            Status = "[녹음 오류] FFmpeg를 찾을 수 없습니다.";
            return;
        }

        string recordingDir = OutputPath;
        if (string.IsNullOrWhiteSpace(recordingDir))
        {
            recordingDir = UserSettingsService.GetDefaultRecordingDirectory();
            Directory.CreateDirectory(recordingDir);
        }
        else if (!Directory.Exists(recordingDir))
        {
            Status = "[녹음 오류] 녹음 저장 폴더가 존재하지 않습니다.";
            return;
        }

        try
        {
            await m_microphoneRecorder.StartAsync(SelectedAudioInputDevice ?? AudioInputDevices[0], recordingDir);
            m_recordingStartedAt = DateTime.Now;
            RecordingElapsed = "00:00:00";
            IsRecording = true;
            StartRecordingTimer();
            Status = $"녹음 중... (저장 위치: {recordingDir})";
        }
        catch (Exception exception)
        {
            Status = $"[녹음 오류] {exception.Message}";
        }
    }

    internal Task StopRecordingForShutdownAsync() => ShutdownAsync();

    public async Task ShutdownAsync()
    {
        if (IsRecording) await StopRecordingAsync();
        m_recordingTimer?.Stop();

        m_downloadCts?.Cancel();
        m_downloadCts?.Dispose();
        m_downloadCts = null;

        m_updateCts?.Cancel();
        m_updateCts?.Dispose();
        m_updateCts = null;

        if (m_microphoneRecorder is not null)
        {
            await m_microphoneRecorder.DisposeAsync();
            m_microphoneRecorder = null;
        }

        m_queueManager.StopProcessing();
        m_cachedSttService?.Dispose();
        m_cachedSttService = null;
        m_cachedApp = null;

        SaveCurrentSettings();
    }

    private async Task StopRecordingAsync()
    {
        if (m_microphoneRecorder is null) return;

        m_recordingTimer?.Stop();
        try
        {
            string path = await m_microphoneRecorder.StopAsync();
            IsRecording = false;
            AddCompletedRecordingToQueue(path);
            Status = $"녹음 저장 및 대기열 추가: {Path.GetFileName(path)}";
        }
        catch (Exception exception)
        {
            IsRecording = false;
            Status = $"[녹음 오류] {exception.Message}";
        }
    }

    private void StartRecordingTimer()
    {
        m_recordingTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        m_recordingTimer.Tick -= OnRecordingTimerTick;
        m_recordingTimer.Tick += OnRecordingTimerTick;
        m_recordingTimer.Start();
    }

    private async void OnRecordingTimerTick(object? sender, EventArgs eventArgs)
    {
        if (!IsRecording) return;
        if (m_microphoneRecorder is not { IsRecording: true })
        {
            await StopRecordingAsync();
            return;
        }

        RecordingElapsed = (DateTime.Now - m_recordingStartedAt).ToString(@"hh\:mm\:ss");
    }

    [RelayCommand]
    private void RemoveJob(JobViewModel? job)
    {
        if (job != null)
        {
            m_queueManager.RemoveJob(job.Id);
        }
    }

    [RelayCommand]
    private void RetryJob(JobViewModel? job)
    {
        if (job == null) return;
        if (m_queueManager.RetryJob(job.Id))
        {
            job.Segments.Clear();
            if (ReferenceEquals(SelectedJob, job))
            {
                RefreshFilteredSegments();
            }
            AddLog($"작업 재시도 대기열 등록: {job.FileName}");
        }
    }

    [RelayCommand]
    private void MoveJobUp(JobViewModel? job)
    {
        if (job != null) m_queueManager.MoveJob(job.Id, -1);
    }

    [RelayCommand]
    private void MoveJobDown(JobViewModel? job)
    {
        if (job != null) m_queueManager.MoveJob(job.Id, 1);
    }

    [RelayCommand]
    private void OpenJobOutput(JobViewModel? job)
    {
        if (job == null) return;

        try
        {
            string? firstFile = job.ExportedFiles.FirstOrDefault(File.Exists);
            string targetDir = !string.IsNullOrWhiteSpace(job.OutputPath) && Directory.Exists(job.OutputPath)
                ? job.OutputPath
                : Path.GetDirectoryName(job.FullPath) ?? string.Empty;

            if (OperatingSystem.IsWindows())
            {
                if (firstFile != null)
                {
                    Process.Start(new ProcessStartInfo("explorer.exe")
                    {
                        Arguments = $"/select,\"{firstFile}\"",
                        UseShellExecute = false
                    });
                    return;
                }
                if (Directory.Exists(targetDir))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe")
                    {
                        ArgumentList = { targetDir },
                        UseShellExecute = false
                    });
                }
                return;
            }

            if (firstFile != null)
            {
                Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-R", firstFile }, UseShellExecute = false });
                return;
            }

            if (Directory.Exists(targetDir))
            {
                Process.Start(new ProcessStartInfo("open") { ArgumentList = { targetDir }, UseShellExecute = false });
            }
        }
        catch (Exception ex)
        {
            Status = $"폴더 열기 실패: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ClearJobs()
    {
        m_queueManager.ClearJobs();
    }

    [RelayCommand]
    private void CancelCurrentJob()
    {
        m_queueManager.CancelCurrentJob();
        AddLog("현재 실행 중인 작업 취소를 요청했습니다.");
    }

    [RelayCommand]
    private void StopTranscription()
    {
        m_queueManager.PauseProcessing();
    }

    [RelayCommand]
    private void StartTranscription()
    {
        if (Jobs.Count == 0)
        {
            Status = "대기열이 비어 있습니다. 영상을 추가해주세요.";
            return;
        }

        string? validationError = ValidatePendingJobModels(m_queueManager.Jobs, fileName => ResolveModelPath(fileName));
        if (validationError != null)
        {
            Status = validationError;
            return;
        }

        bool needsVad = m_queueManager.Jobs.Any(j =>
            (j.Status == JobStatus.Pending || j.Status == JobStatus.Scheduled) && j.UseVad);
        if (needsVad && ResolveModelPath(ModelStorageService.VadModelFileName) == null)
        {
            Status = "오류: Silero VAD 모델이 없습니다. [VAD 받기] 버튼을 눌러 다운로드해주세요.";
            return;
        }

        m_queueManager.ResumeProcessing();
    }

    [RelayCommand]
    private async Task DownloadModelAsync(string? fileName)
    {
        var model = AvailableModels.FirstOrDefault(m => m.FileName == (fileName ?? SelectedModel));
        if (model == null) return;

        m_downloadCts?.Cancel();
        m_downloadCts?.Dispose();
        m_downloadCts = new CancellationTokenSource();
        CancellationToken token = m_downloadCts.Token;

        IsDownloading = true;
        DownloadProgress = 0;
        Status = $"{model.Name} 모델 다운로드 중...";

        try
        {
            string url = $"https://huggingface.co/ggerganov/whisper.cpp/resolve/main/{model.FileName}";
            string destinationPath = Path.Combine(GetPrimaryModelsDirectory(), model.FileName);

            var progress = new Progress<double>(p => DownloadProgress = p);

            using var client = new HttpClient();
            await DownloadModelFileAsync(client, url, destinationPath, progress, token);

            Status = $"{model.Name} 다운로드 완료!";
            RefreshAvailableModels();
        }
        catch (OperationCanceledException)
        {
            Status = $"{model.Name} 다운로드가 취소되었습니다.";
        }
        catch (Exception ex)
        {
            Status = $"다운로드 실패: {ex.Message}";
        }
        finally
        {
            IsDownloading = false;
            m_downloadCts?.Dispose();
            m_downloadCts = null;
        }
    }

    [RelayCommand]
    private async Task DownloadVadModelAsync()
    {
        m_downloadCts?.Cancel();
        m_downloadCts?.Dispose();
        m_downloadCts = new CancellationTokenSource();
        CancellationToken token = m_downloadCts.Token;

        IsDownloading = true;
        DownloadProgress = 0;
        Status = "Silero VAD 모델 다운로드 중...";

        try
        {
            string destinationPath = Path.Combine(GetPrimaryModelsDirectory(), ModelStorageService.VadModelFileName);
            var progress = new Progress<double>(p => DownloadProgress = p);

            using var client = new HttpClient();
            await DownloadModelFileAsync(client, ModelStorageService.VadModelDownloadUrl, destinationPath, progress, token);

            Status = "Silero VAD 모델 다운로드 완료!";
            OnPropertyChanged(nameof(IsVadModelDownloaded));
            OnPropertyChanged(nameof(ShowVadDownloadButton));
        }
        catch (OperationCanceledException)
        {
            Status = "Silero VAD 모델 다운로드가 취소되었습니다.";
        }
        catch (Exception ex)
        {
            Status = $"VAD 다운로드 실패: {ex.Message}";
        }
        finally
        {
            IsDownloading = false;
            m_downloadCts?.Dispose();
            m_downloadCts = null;
        }
    }

    public void ImportLocalModel(string sourceFilePath)
    {
        try
        {
            string importedFileName = ModelStorageService.ImportLocalModel(sourceFilePath);
            RefreshAvailableModels();
            SelectedModel = importedFileName;
            Status = $"로컬 모델 추가됨: {importedFileName}";
        }
        catch (Exception ex)
        {
            Status = $"로컬 모델 추가 실패: {ex.Message}";
        }
    }

    [RelayCommand]
    private void CancelDownload()
    {
        m_downloadCts?.Cancel();
    }

    [RelayCommand]
    private void DeleteSelectedModel()
    {
        if (string.IsNullOrWhiteSpace(SelectedModel)) return;
        if (ModelStorageService.DeletePrimaryModel(SelectedModel))
        {
            Status = $"모델 삭제됨: {SelectedModel}";
            RefreshAvailableModels();
        }
        else
        {
            Status = "사용자 모델 폴더에서 삭제할 파일이 없습니다.";
        }
    }

    [RelayCommand]
    private async Task CopyJobTranscriptTextAsync()
    {
        if (SelectedJob == null || SelectedJob.Segments.Count == 0)
        {
            Status = "복사할 전사 결과가 없습니다.";
            return;
        }

        string text = string.Join(Environment.NewLine, SelectedJob.Segments.Select(s => s.Text));
        await CopyToClipboardAsync(text);
        Status = "전사 텍스트가 클립보드에 복사되었습니다.";
    }

    [RelayCommand]
    private async Task CopyJobTranscriptSrtAsync()
    {
        if (SelectedJob == null || SelectedJob.Segments.Count == 0)
        {
            Status = "복사할 전사 결과가 없습니다.";
            return;
        }

        string srt = string.Join(Environment.NewLine, SelectedJob.Segments.Select((s, i) => s.ToSrtBlock(i + 1)));
        await CopyToClipboardAsync(srt);
        Status = "SRT 형식 자막이 클립보드에 복사되었습니다.";
    }

    [RelayCommand]
    private async Task CopyLogsAsync()
    {
        var allLogs = string.Join(Environment.NewLine, Logs);
        await CopyToClipboardAsync(allLogs);
        Status = "전체 로그가 클립보드에 복사되었습니다.";
    }

    [RelayCommand]
    private async Task CopySelectedLogAsync()
    {
        if (string.IsNullOrEmpty(SelectedLog)) return;
        await CopyToClipboardAsync(SelectedLog);
        Status = "선택한 로그가 클립보드에 복사되었습니다.";
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        await CheckForUpdatesInternalAsync(silent: false);
    }

    public async Task CheckForUpdatesSilentlyAsync()
    {
        if (!AutoCheckUpdates) return;
        await CheckForUpdatesInternalAsync(silent: true);
    }

    private async Task CheckForUpdatesInternalAsync(bool silent)
    {
        if (IsCheckingUpdate) return;
        IsCheckingUpdate = true;
        if (!silent)
        {
            Status = "GitHub에서 최신 버전을 확인 중...";
        }

        try
        {
            using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            UpdateCheckResult result = await GitHubUpdateService.CheckForUpdateAsync(
                httpClient,
                CurrentVersion,
                OperatingSystem.IsMacOS(),
                OperatingSystem.IsWindows());

            m_latestUpdateResult = result;
            if (result.IsUpdateAvailable)
            {
                UpdateAvailableVersion = $"v{result.LatestVersion}";
                HasUpdateAsset = result.PlatformAsset != null;
                UpdateBannerMessage = HasUpdateAsset
                    ? $"새 버전({UpdateAvailableVersion})이 출시되었습니다. 클릭하여 자동 업데이트할 수 있습니다."
                    : $"새 버전({UpdateAvailableVersion})이 출시되었습니다. 릴리즈 페이지에서 직접 다운로드하세요.";
                IsUpdateBannerVisible = true;
                Status = $"업데이트 가능: {UpdateAvailableVersion}";
            }
            else if (!silent)
            {
                IsUpdateBannerVisible = false;
                Status = $"현재 최신 버전({CurrentVersionText})입니다.";
            }
        }
        catch (Exception ex)
        {
            if (!silent)
            {
                Status = $"업데이트 확인 실패: {ex.Message}";
            }
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    [RelayCommand]
    private async Task ApplyUpdateAsync()
    {
        if (m_latestUpdateResult is not { IsUpdateAvailable: true, PlatformAsset: { } asset })
        {
            return;
        }

        if (IsProcessing || IsRecording)
        {
            Status = "녹음 또는 변환 작업 중에는 업데이트를 적용할 수 없습니다.";
            return;
        }

        m_updateCts?.Cancel();
        m_updateCts?.Dispose();
        m_updateCts = new CancellationTokenSource();
        CancellationToken token = m_updateCts.Token;

        IsDownloadingUpdate = true;
        UpdateDownloadProgress = 0;
        UpdateBannerMessage = $"{asset.Name} 다운로드 및 무결성 검증 중...";

        try
        {
            string updateDir = Path.Combine(Path.GetTempPath(), "VideoToTexter", "Updates");
            string zipPath = Path.Combine(updateDir, asset.Name);
            var progress = new Progress<double>(p => UpdateDownloadProgress = p);

            using var httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            await GitHubUpdateService.DownloadAndVerifyUpdateAsync(
                httpClient,
                asset.DownloadUrl,
                zipPath,
                m_latestUpdateResult.ExpectedSha256,
                OperatingSystem.IsMacOS(),
                OperatingSystem.IsWindows(),
                progress,
                token);

            InstallTarget installTarget = GitHubUpdateService.TryResolveInstallTarget(
                AppDomain.CurrentDomain.BaseDirectory,
                OperatingSystem.IsMacOS(),
                OperatingSystem.IsWindows());

            if (!installTarget.CanApplyInPlace)
            {
                UpdateBannerMessage = $"검증 완료: 개발 실행 모드에서는 자동 교체를 건너뜁니다 ({zipPath})";
                Status = "업데이트 패키지 검증 완료 (개발 모드)";
                RevealFileInExplorerOrFinder(zipPath);
                return;
            }

            int pid = Environment.ProcessId;
            string script = installTarget.IsMacOsAppBundle
                ? GitHubUpdateService.BuildMacOsUpdateScript(pid, zipPath, installTarget.TargetPath)
                : GitHubUpdateService.BuildWindowsUpdateScript(pid, zipPath, installTarget.TargetPath);

            UpdateBannerMessage = "업데이트 적용을 위해 앱을 재시작합니다...";
            GitHubUpdateService.LaunchUpdaterScript(script, installTarget.IsMacOsAppBundle);
            RequestAppShutdown?.Invoke();
        }
        catch (OperationCanceledException)
        {
            UpdateBannerMessage = "업데이트 다운로드가 취소되었습니다.";
            Status = "업데이트 다운로드 취소됨";
        }
        catch (Exception ex)
        {
            UpdateBannerMessage = $"업데이트 실패: {ex.Message}";
            Status = $"업데이트 실패: {ex.Message}";
        }
        finally
        {
            IsDownloadingUpdate = false;
            m_updateCts?.Dispose();
            m_updateCts = null;
        }
    }

    [RelayCommand]
    private void CancelUpdateDownload()
    {
        m_updateCts?.Cancel();
    }

    [RelayCommand]
    private void OpenReleasePage()
    {
        string url = m_latestUpdateResult?.ReleaseUrl ?? GitHubUpdateService.DefaultReleasesPageUrl;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo("cmd.exe") { Arguments = $"/c start \"\" \"{url}\"", UseShellExecute = false, CreateNoWindow = true });
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open") { ArgumentList = { url }, UseShellExecute = false });
            }
        }
        catch (Exception ex)
        {
            Status = $"릴리즈 페이지 열기 실패: {ex.Message}";
        }
    }

    [RelayCommand]
    private void DismissUpdateBanner()
    {
        IsUpdateBannerVisible = false;
    }

    private static void RevealFileInExplorerOrFinder(string filePath)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{filePath}\"", UseShellExecute = false });
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-R", filePath }, UseShellExecute = false });
            }
        }
        catch { }
    }

    [RelayCommand]
    private void ClearLogs()
    {
        Logs.Clear();
    }

    private async Task CopyToClipboardAsync(string text)
    {
        if (global::Avalonia.Application.Current?.ApplicationLifetime is global::Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            var clipboard = desktop.MainWindow?.Clipboard;
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(text);
            }
        }
    }
}

public partial class ModelInfo : ObservableObject
{
    [ObservableProperty]
    private string m_name = string.Empty;

    [ObservableProperty]
    private string m_fileName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private string m_approxSizeText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private bool m_isDownloaded;

    public string StatusText => IsDownloaded ? "[다운로드됨]" : "[미다운로드]";
    public string DisplayName => string.IsNullOrEmpty(ApproxSizeText)
        ? $"{Name} {StatusText}"
        : $"{Name} ({ApproxSizeText}) {StatusText}";
}
