using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using VideoToText.Core;

namespace VideoToText.Infrastructure
{
    /// <summary>
    /// [설명]: 타임스탬프·신뢰도·텍스트를 포함한 JSON 배열 포맷으로 저장하는 구현체입니다.
    /// </summary>
    public class JsonSubtitleExporter : ISubtitleExportService
    {
        public string FileExtension => ".json";

        public async Task ExportAsync(IEnumerable<TranscriptionResultDTO> results, string outputPath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("[");

            int index = 1;
            bool first = true;
            foreach (var segment in results)
            {
                if (!first)
                {
                    sb.AppendLine(",");
                }
                first = false;

                string startStr = FormatTime(segment.Start);
                string endStr = FormatTime(segment.End);
                string startSeconds = segment.Start.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
                string endSeconds = segment.End.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
                string probability = segment.Probability.ToString("0.####", CultureInfo.InvariantCulture);
                string escapedText = EscapeJsonString(segment.Text?.Trim() ?? string.Empty);

                sb.Append("  { ");
                sb.Append($"\"index\": {index}, ");
                sb.Append($"\"start\": \"{startStr}\", ");
                sb.Append($"\"end\": \"{endStr}\", ");
                sb.Append($"\"startSeconds\": {startSeconds}, ");
                sb.Append($"\"endSeconds\": {endSeconds}, ");
                sb.Append($"\"probability\": {probability}, ");
                sb.Append($"\"text\": \"{escapedText}\"");
                sb.Append(" }");

                index++;
            }

            if (!first)
            {
                sb.AppendLine();
            }
            sb.AppendLine("]");

            using (var stream = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                await writer.WriteAsync(sb.ToString());
            }
            Console.WriteLine($"[JSON 저장 완료]: {Path.GetFileName(outputPath)}");
        }

        private static string FormatTime(TimeSpan time)
        {
            int totalHours = (int)time.TotalHours;
            return string.Format(CultureInfo.InvariantCulture, "{0:D2}:{1:D2}:{2:D2}.{3:D3}",
                totalHours,
                time.Minutes,
                time.Seconds,
                time.Milliseconds);
        }

        private static string EscapeJsonString(string value)
        {
            var sb = new StringBuilder(value.Length);
            foreach (char ch in value)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < ' ')
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:X4}", (int)ch);
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
