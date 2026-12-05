using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using VideoToText.Core;

namespace VideoToText.Avalonia.ViewModels
{
    public sealed class TranscriptSegmentViewModel
    {
        public TimeSpan Start { get; }
        public TimeSpan End { get; }
        public string TimestampText { get; }
        public string Text { get; }

        public TranscriptSegmentViewModel(TranscriptionResultDTO dto)
        {
            Start = dto.Start;
            End = dto.End;
            TimestampText = $"[{FormatShortTime(dto.Start)} → {FormatShortTime(dto.End)}]";
            Text = dto.Text?.Trim() ?? string.Empty;
        }

        public string ToSrtBlock(int index)
        {
            return $"{index}{Environment.NewLine}{FormatSrtTime(Start)} --> {FormatSrtTime(End)}{Environment.NewLine}{Text}{Environment.NewLine}";
        }

        private static string FormatShortTime(TimeSpan time)
        {
            int totalHours = (int)time.TotalHours;
            return $"{totalHours:D2}:{time.Minutes:D2}:{time.Seconds:D2}";
        }

        private static string FormatSrtTime(TimeSpan time)
        {
            int totalHours = (int)time.TotalHours;
            return $"{totalHours:D2}:{time.Minutes:D2}:{time.Seconds:D2},{time.Milliseconds:D3}";
        }
    }

    /// <summary>
    /// [설명]: 개별 변환 작업(Job)의 상태를 UI에 표시하기 위한 뷰모델입니다.
    /// </summary>
    public partial class JobViewModel : ViewModelBase
    {
        internal readonly TranscriptionJobDTO m_dto;

        [ObservableProperty]
        private string m_statusMessage;

        [ObservableProperty]
        private float m_progress;

        [ObservableProperty]
        private JobStatus m_status;

        public ObservableCollection<TranscriptSegmentViewModel> Segments { get; } = new();

        public Guid Id => m_dto.Id;
        public string FileName => Path.GetFileName(m_dto.VideoPath);
        public string FullPath => m_dto.VideoPath;
        public string OutputPath => m_dto.OutputPath;
        public string ModelName => m_dto.ModelName;
        public string Language => m_dto.Language;
        public string? ScheduledTimeText => m_dto.ScheduledTime?.ToString("HH:mm:ss");
        public IReadOnlyList<string> ExportedFiles => m_dto.ExportedFiles;
        public bool HasExportedFiles => m_dto.ExportedFiles.Count > 0;

        public string OptionsSummary
        {
            get
            {
                string shortModel = ModelName.Replace("ggml-", string.Empty, StringComparison.OrdinalIgnoreCase)
                                             .Replace(".bin", string.Empty, StringComparison.OrdinalIgnoreCase);
                var formats = new List<string>(4);
                if (m_dto.ExportSrt) formats.Add("SRT");
                if (m_dto.ExportTxt) formats.Add("TXT");
                if (m_dto.ExportVtt) formats.Add("VTT");
                if (m_dto.ExportJson) formats.Add("JSON");
                string formatText = formats.Count > 0 ? string.Join(",", formats) : "SRT,TXT";
                string langText = m_dto.TranslateToEnglish ? $"{m_dto.Language}→en" : m_dto.Language;
                string vadText = m_dto.UseVad ? " · VAD" : string.Empty;
                return $"{shortModel} · {langText} · {formatText}{vadText}";
            }
        }

        public bool IsRunning => Status == JobStatus.Running;
        public bool IsCompleted => Status == JobStatus.Completed;
        public bool IsFailed => Status == JobStatus.Failed;
        public bool IsCancelled => Status == JobStatus.Cancelled;
        public bool IsPending => Status == JobStatus.Pending;
        public bool IsScheduled => Status == JobStatus.Scheduled;
        public bool CanRetry => IsFailed || IsCancelled;
        public bool CanRemove => !IsRunning;
        public bool CanMove => !IsRunning;

        public string StatusBadgeText => Status switch
        {
            JobStatus.Running => "진행 중",
            JobStatus.Completed => "완료",
            JobStatus.Failed => "실패",
            JobStatus.Cancelled => "취소",
            JobStatus.Scheduled => "예약",
            _ => "대기"
        };

        public string StatusBadgeColor => Status switch
        {
            JobStatus.Running => "#00BFA5",
            JobStatus.Completed => "#2E7D32",
            JobStatus.Failed => "#C62828",
            JobStatus.Cancelled => "#6D4C41",
            JobStatus.Scheduled => "#1565C0",
            _ => "#424242"
        };

        public JobViewModel(TranscriptionJobDTO dto)
        {
            m_dto = dto ?? throw new ArgumentNullException(nameof(dto));
            m_statusMessage = dto.StatusMessage;
            m_progress = dto.Progress;
            m_status = dto.Status;
        }

        /// <summary>
        /// [설명]: DTO의 최신 상태를 뷰모델 프로퍼티에 명시적으로 동기화합니다.
        /// </summary>
        public void UpdateFromDto()
        {
            StatusMessage = m_dto.StatusMessage;
            Progress = m_dto.Progress;
            Status = m_dto.Status;

            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(IsCompleted));
            OnPropertyChanged(nameof(IsFailed));
            OnPropertyChanged(nameof(IsCancelled));
            OnPropertyChanged(nameof(IsPending));
            OnPropertyChanged(nameof(IsScheduled));
            OnPropertyChanged(nameof(CanRetry));
            OnPropertyChanged(nameof(CanRemove));
            OnPropertyChanged(nameof(CanMove));
            OnPropertyChanged(nameof(HasExportedFiles));
            OnPropertyChanged(nameof(ExportedFiles));
            OnPropertyChanged(nameof(ScheduledTimeText));
            OnPropertyChanged(nameof(StatusBadgeText));
            OnPropertyChanged(nameof(StatusBadgeColor));
            OnPropertyChanged(nameof(OptionsSummary));
        }
    }
}
