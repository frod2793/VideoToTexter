using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using VideoToText.Core;

namespace VideoToText.Infrastructure
{
    /// <summary>
    /// [설명]: 표준 WebVTT(.vtt) 자막 포맷으로 데이터를 저장하는 구현체입니다.
    /// </summary>
    public class VttSubtitleExporter : ISubtitleExportService
    {
        public string FileExtension => ".vtt";

        public async Task ExportAsync(IEnumerable<TranscriptionResultDTO> results, string outputPath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("WEBVTT");
            sb.AppendLine();

            foreach (var segment in results)
            {
                string startTime = FormatTime(segment.Start);
                string endTime = FormatTime(segment.End);
                sb.AppendLine($"{startTime} --> {endTime}");
                sb.AppendLine(segment.Text.Trim());
                sb.AppendLine();
            }

            using (var stream = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                await writer.WriteAsync(sb.ToString());
            }
            Console.WriteLine($"[VTT 저장 완료]: {Path.GetFileName(outputPath)}");
        }

        private static string FormatTime(TimeSpan time)
        {
            int totalHours = (int)time.TotalHours;
            return string.Format("{0:D2}:{1:D2}:{2:D2}.{3:D3}",
                totalHours,
                time.Minutes,
                time.Seconds,
                time.Milliseconds);
        }
    }
}
