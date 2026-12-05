using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace VideoToText.Avalonia.Services;

public sealed record ModelCatalogEntry(string Name, string FileName, string ApproxSizeText);

public static class ModelStorageService
{
    public const string VadModelFileName = "ggml-silero-v6.2.0.bin";
    public const string VadModelDownloadUrl = "https://huggingface.co/ggml-org/whisper-vad/resolve/main/ggml-silero-v6.2.0.bin";

    public static IReadOnlyList<ModelCatalogEntry> Catalog { get; } = new ModelCatalogEntry[]
    {
        new("tiny", "ggml-tiny.bin", "~75MB"),
        new("base", "ggml-base.bin", "~142MB"),
        new("small", "ggml-small.bin", "~466MB"),
        new("medium", "ggml-medium.bin", "~1.5GB"),
        new("large-v1", "ggml-large-v1.bin", "~3.1GB"),
        new("large-v2", "ggml-large-v2.bin", "~3.1GB"),
        new("large-v3", "ggml-large-v3.bin", "~3.1GB"),
        new("large-v3-turbo", "ggml-large-v3-turbo.bin", "~1.6GB"),
        new("large-v3-turbo-q5_0", "ggml-large-v3-turbo-q5_0.bin", "~574MB"),
        new("large-v3-turbo-q8_0", "ggml-large-v3-turbo-q8_0.bin", "~874MB")
    };

    public static string GetPrimaryModelsDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VideoTexter",
            "Models");
    }

    public static string GetLegacyModelsDirectory()
    {
        return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Models");
    }

    public static string? ResolveModelPath(string fileName, string? primaryDir = null, string? legacyDir = null)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;

        string primary = primaryDir ?? GetPrimaryModelsDirectory();
        string primaryPath = Path.Combine(primary, fileName);
        if (File.Exists(primaryPath)) return primaryPath;

        string legacy = legacyDir ?? GetLegacyModelsDirectory();
        string legacyPath = Path.Combine(legacy, fileName);
        if (File.Exists(legacyPath)) return legacyPath;

        return null;
    }

    public static bool DeletePrimaryModel(string fileName, string? primaryDir = null)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;

        string primary = primaryDir ?? GetPrimaryModelsDirectory();
        string primaryPath = Path.Combine(primary, fileName);
        if (!File.Exists(primaryPath)) return false;

        File.Delete(primaryPath);
        return true;
    }

    public static long? GetModelSizeBytes(string fileName, string? primaryDir = null, string? legacyDir = null)
    {
        string? resolved = ResolveModelPath(fileName, primaryDir, legacyDir);
        if (resolved == null || !File.Exists(resolved)) return null;
        return new FileInfo(resolved).Length;
    }

    public static IReadOnlyList<ModelCatalogEntry> DiscoverCustomModels(string? primaryDir = null, string? legacyDir = null)
    {
        var catalogSet = new HashSet<string>(Catalog.Select(c => c.FileName), StringComparer.OrdinalIgnoreCase);
        var discovered = new List<ModelCatalogEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string dir in new[] { primaryDir ?? GetPrimaryModelsDirectory(), legacyDir ?? GetLegacyModelsDirectory() })
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;

            foreach (string file in Directory.EnumerateFiles(dir, "*.bin", SearchOption.TopDirectoryOnly))
            {
                string fileName = Path.GetFileName(file);
                if (catalogSet.Contains(fileName)) continue;
                if (fileName.StartsWith("ggml-silero", StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(fileName)) continue;

                long sizeBytes = new FileInfo(file).Length;
                string sizeText = FormatSizeText(sizeBytes);
                string displayName = Path.GetFileNameWithoutExtension(fileName);
                discovered.Add(new ModelCatalogEntry(displayName, fileName, sizeText));
            }
        }

        return discovered;
    }

    public static string ImportLocalModel(string sourceFilePath, string? primaryDir = null)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException("가져올 모델 파일을 찾을 수 없습니다.", sourceFilePath);
        }

        if (!string.Equals(Path.GetExtension(sourceFilePath), ".bin", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("GGML Whisper 모델(.bin) 파일만 가져올 수 있습니다.");
        }

        string fileName = Path.GetFileName(sourceFilePath);
        if (fileName.StartsWith("ggml-silero", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Silero VAD 모델은 Whisper 모델 목록에 추가할 수 없습니다.");
        }

        string targetDir = primaryDir ?? GetPrimaryModelsDirectory();
        if (!Directory.Exists(targetDir))
        {
            Directory.CreateDirectory(targetDir);
        }

        string destPath = Path.Combine(targetDir, fileName);
        if (!string.Equals(Path.GetFullPath(sourceFilePath), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceFilePath, destPath, overwrite: true);
        }

        return fileName;
    }

    private static string FormatSizeText(long bytes)
    {
        double mb = bytes / (1024.0 * 1024.0);
        if (mb >= 1024.0)
        {
            return $"~{mb / 1024.0:F1}GB";
        }
        return $"~{Math.Max(1, Math.Round(mb)):F0}MB";
    }

    public static async Task DownloadModelFileAsync(
        HttpClient httpClient,
        string url,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string partPath = destinationPath + ".part";
        if (File.Exists(partPath))
        {
            try { File.Delete(partPath); } catch { }
        }

        using var response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        long? contentLength = response.Content.Headers.ContentLength;
        long totalRead = 0;

        try
        {
            using (var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken))
            using (var fileStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, useAsync: true))
            {
                byte[] buffer = new byte[8192];
                int readCount;
                while ((readCount = await contentStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
                {
                    await fileStream.WriteAsync(buffer, 0, readCount, cancellationToken);
                    totalRead += readCount;
                    if (contentLength.HasValue && contentLength.Value > 0)
                    {
                        progress?.Report((double)totalRead / contentLength.Value * 100.0);
                    }
                }
                await fileStream.FlushAsync(cancellationToken);
            }

            if (contentLength.HasValue && contentLength.Value >= 0 && totalRead != contentLength.Value)
            {
                throw new IOException($"다운로드된 바이트 수({totalRead})가 Content-Length({contentLength.Value})와 일치하지 않습니다.");
            }

            File.Move(partPath, destinationPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(partPath)) File.Delete(partPath);
            }
            catch { }
            throw;
        }
    }
}
