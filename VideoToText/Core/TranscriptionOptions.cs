using System;

namespace VideoToText.Core
{
    /// <summary>
    /// [설명]: 출력 경로에 동일한 이름의 결과 파일이 이미 존재할 때의 처리 정책입니다.
    /// </summary>
    public enum ExportConflictPolicy
    {
        FailPreserveExisting,
        AutoRename,
        Overwrite
    }

    /// <summary>
    /// [설명]: 음성 인식 및 결과 내보내기 옵션을 보관합니다.
    /// </summary>
    public sealed class TranscriptionOptions
    {
        public string Language { get; set; } = "ko";
        public bool TranslateToEnglish { get; set; }
        public int ThreadCount { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        public bool UseMetalGpu { get; set; }
        public bool UseVad { get; set; }
        public string? VadModelPath { get; set; }
        public ExportConflictPolicy ConflictPolicy { get; set; } = ExportConflictPolicy.FailPreserveExisting;
        public bool ExportSrt { get; set; } = true;
        public bool ExportTxt { get; set; } = true;
        public bool ExportVtt { get; set; }
        public bool ExportJson { get; set; }
    }
}
