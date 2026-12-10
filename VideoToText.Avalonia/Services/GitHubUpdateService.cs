using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VideoToText.Avalonia.Services;

public sealed record GitHubReleaseAsset(string Name, string DownloadUrl, long Size, string? Digest);

public sealed record GitHubReleaseInfo(
    string TagName,
    string Name,
    string Body,
    string HtmlUrl,
    bool IsPrerelease,
    bool IsDraft,
    IReadOnlyList<GitHubReleaseAsset> Assets);

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseName,
    string ReleaseNotes,
    string ReleaseUrl,
    GitHubReleaseAsset? PlatformAsset,
    string? ExpectedSha256);

public sealed record InstallTarget(bool CanApplyInPlace, string TargetPath, bool IsMacOsAppBundle);

public static class GitHubUpdateService
{
    public const string DefaultLatestReleaseApiUrl = "https://api.github.com/repos/frod2793/VideoToTexter/releases/latest";
    public const string DefaultReleasesPageUrl = "https://github.com/frod2793/VideoToTexter/releases/latest";

    private static readonly Regex s_sha256Pattern = new(@"\b[0-9a-fA-F]{64}\b", RegexOptions.Compiled);

    public static string GetCurrentVersion()
    {
        Assembly assembly = typeof(GitHubUpdateService).Assembly;
        string? infoVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            string normalized = infoVersion.Split('+')[0].Trim().TrimStart('v', 'V');
            if (TryParseVersion(normalized, out Version parsed))
            {
                return $"{parsed.Major}.{parsed.Minor}.{Math.Max(0, parsed.Build)}";
            }
        }

        Version? asmVersion = assembly.GetName().Version;
        if (asmVersion != null)
        {
            return $"{asmVersion.Major}.{asmVersion.Minor}.{Math.Max(0, asmVersion.Build)}";
        }

        return "1.0.0";
    }

    public static bool TryParseVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string cleaned = raw.Trim().TrimStart('v', 'V');
        int plusIdx = cleaned.IndexOf('+');
        if (plusIdx >= 0) cleaned = cleaned.Substring(0, plusIdx);
        int dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0) cleaned = cleaned.Substring(0, dashIdx);

        if (!Version.TryParse(cleaned, out Version? parsed)) return false;

        version = new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build),
            Math.Max(0, parsed.Revision));
        return true;
    }

    public static bool IsNewerVersion(string currentVersion, string latestTag)
    {
        if (!TryParseVersion(currentVersion, out Version current)) return false;
        if (!TryParseVersion(latestTag, out Version latest)) return false;
        return latest > current;
    }

    public static GitHubReleaseInfo ParseReleaseJson(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        string tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
        string name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? tagName : tagName;
        string body = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;
        string htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? DefaultReleasesPageUrl : DefaultReleasesPageUrl;
        bool prerelease = root.TryGetProperty("prerelease", out var preEl) && preEl.ValueKind == JsonValueKind.True;
        bool draft = root.TryGetProperty("draft", out var draftEl) && draftEl.ValueKind == JsonValueKind.True;

        var assets = new List<GitHubReleaseAsset>();
        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement assetEl in assetsEl.EnumerateArray())
            {
                string assetName = assetEl.TryGetProperty("name", out var aName) ? aName.GetString() ?? string.Empty : string.Empty;
                string downloadUrl = assetEl.TryGetProperty("browser_download_url", out var aUrl) ? aUrl.GetString() ?? string.Empty : string.Empty;
                long size = assetEl.TryGetProperty("size", out var aSize) && aSize.TryGetInt64(out long parsedSize) ? parsedSize : 0;
                string? digest = assetEl.TryGetProperty("digest", out var aDigest) && aDigest.ValueKind == JsonValueKind.String
                    ? aDigest.GetString()
                    : null;

                if (!string.IsNullOrWhiteSpace(assetName) && !string.IsNullOrWhiteSpace(downloadUrl))
                {
                    assets.Add(new GitHubReleaseAsset(assetName, downloadUrl, size, digest));
                }
            }
        }

        return new GitHubReleaseInfo(tagName, name, body, htmlUrl, prerelease, draft, assets);
    }

    public static GitHubReleaseAsset? SelectAssetForPlatform(
        IReadOnlyList<GitHubReleaseAsset> assets,
        bool isMacOS,
        bool isWindows)
    {
        if (assets == null || assets.Count == 0) return null;

        if (isMacOS)
        {
            return assets.FirstOrDefault(a => string.Equals(a.Name, "VideoTexter_Standalone_osx-arm64.zip", StringComparison.OrdinalIgnoreCase))
                ?? assets.FirstOrDefault(a => a.Name.Contains("osx", StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        }

        if (isWindows)
        {
            return assets.FirstOrDefault(a => string.Equals(a.Name, "VideoTexter_Standalone_win-x64.zip", StringComparison.OrdinalIgnoreCase))
                ?? assets.FirstOrDefault(a => a.Name.Contains("win-x64", StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        }

        return null;
    }

    public static string? ExtractExpectedSha256(GitHubReleaseAsset? asset, string? releaseBody)
    {
        if (asset != null && !string.IsNullOrWhiteSpace(asset.Digest))
        {
            string digest = asset.Digest.Trim();
            if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                digest = digest.Substring("sha256:".Length).Trim();
            }
            if (s_sha256Pattern.IsMatch(digest))
            {
                return s_sha256Pattern.Match(digest).Value.ToLowerInvariant();
            }
        }

        if (asset != null && !string.IsNullOrWhiteSpace(releaseBody))
        {
            foreach (string line in releaseBody.Split('\n'))
            {
                if (line.Contains(asset.Name, StringComparison.OrdinalIgnoreCase))
                {
                    Match m = s_sha256Pattern.Match(line);
                    if (m.Success)
                    {
                        return m.Value.ToLowerInvariant();
                    }
                }
            }
        }

        return null;
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync(
        HttpClient httpClient,
        string currentVersion,
        bool isMacOS,
        bool isWindows,
        string? apiUrl = null,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl ?? DefaultLatestReleaseApiUrl);
        request.Headers.UserAgent.ParseAdd($"VideoTexter/{currentVersion}");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        string json = await response.Content.ReadAsStringAsync(cancellationToken);
        GitHubReleaseInfo release = ParseReleaseJson(json);

        if (release.IsDraft || release.IsPrerelease)
        {
            return new UpdateCheckResult(false, currentVersion, currentVersion, release.Name, release.Body, release.HtmlUrl, null, null);
        }

        bool newer = IsNewerVersion(currentVersion, release.TagName);
        GitHubReleaseAsset? asset = SelectAssetForPlatform(release.Assets, isMacOS, isWindows);
        string? sha256 = ExtractExpectedSha256(asset, release.Body);

        return new UpdateCheckResult(
            newer,
            currentVersion,
            release.TagName.TrimStart('v', 'V'),
            release.Name,
            release.Body,
            release.HtmlUrl,
            asset,
            sha256);
    }

    public static async Task DownloadAndVerifyUpdateAsync(
        HttpClient httpClient,
        string downloadUrl,
        string destinationZipPath,
        string? expectedSha256,
        bool isMacOS,
        bool isWindows,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string? dir = Path.GetDirectoryName(destinationZipPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string partPath = destinationZipPath + ".part";
        if (File.Exists(partPath))
        {
            try { File.Delete(partPath); } catch { }
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
        request.Headers.UserAgent.ParseAdd("VideoTexter-Updater");

        using HttpResponseMessage response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        long? contentLength = response.Content.Headers.ContentLength;
        long totalRead = 0;

        try
        {
            using (Stream contentStream = await response.Content.ReadAsStreamAsync(cancellationToken))
            using (var fileStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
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
                throw new IOException($"업데이트 다운로드 크기 불일치: {totalRead} / {contentLength.Value}");
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                string actualHash = ComputeFileSha256(partPath);
                if (!string.Equals(actualHash, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"업데이트 SHA-256 검증 실패 (기대: {expectedSha256}, 실제: {actualHash})");
                }
            }

            VerifyArchiveStructure(partPath, isMacOS, isWindows);
            File.Move(partPath, destinationZipPath, overwrite: true);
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

    private static string ComputeFileSha256(string filePath)
    {
        using FileStream stream = File.OpenRead(filePath);
        byte[] hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void VerifyArchiveStructure(string zipPath, bool isMacOS, bool isWindows)
    {
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(zipPath);
            if (isMacOS)
            {
                bool hasMacExecutable = archive.Entries.Any(e =>
                    string.Equals(e.FullName.Replace('\\', '/'), "VideoTexter.app/Contents/MacOS/VideoToText.Avalonia", StringComparison.Ordinal));
                if (!hasMacExecutable)
                {
                    throw new InvalidDataException("macOS 업데이트 패키지에 VideoTexter.app 실행 파일이 없습니다.");
                }
            }
            else if (isWindows)
            {
                bool hasWinExecutable = archive.Entries.Any(e =>
                    string.Equals(e.FullName.Replace('\\', '/'), "VideoTexter/VideoToText.Avalonia.exe", StringComparison.OrdinalIgnoreCase));
                if (!hasWinExecutable)
                {
                    throw new InvalidDataException("Windows 업데이트 패키지에 VideoToText.Avalonia.exe가 없습니다.");
                }
            }
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"업데이트 ZIP 파일이 손상되었습니다: {ex.Message}", ex);
        }
    }

    public static InstallTarget TryResolveInstallTarget(string baseDirectory, bool isMacOS, bool isWindows)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            return new InstallTarget(false, string.Empty, false);
        }

        string trimmed = baseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (isMacOS)
        {
            const string suffix = ".app/Contents/MacOS";
            string normalized = trimmed.Replace('\\', '/');
            if (normalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                string appBundle = normalized.Substring(0, normalized.Length - "/Contents/MacOS".Length);
                return new InstallTarget(true, appBundle, true);
            }
            return new InstallTarget(false, trimmed, false);
        }

        if (isWindows)
        {
            bool isDevBuild = trimmed.Contains("\\bin\\Debug", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("\\bin\\Release", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("/bin/Debug", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("/bin/Release", StringComparison.OrdinalIgnoreCase);

            string exePath = Path.Combine(trimmed, "VideoToText.Avalonia.exe");
            if (!isDevBuild && File.Exists(exePath))
            {
                return new InstallTarget(true, trimmed, false);
            }
            return new InstallTarget(false, trimmed, false);
        }

        return new InstallTarget(false, trimmed, false);
    }

    public static string BuildMacOsUpdateScript(int parentPid, string zipPath, string targetAppPath)
    {
        string qZip = EscapeBashSingleQuote(zipPath);
        string qTarget = EscapeBashSingleQuote(targetAppPath);
        return $$"""
#!/bin/bash
set -euo pipefail

PARENT_PID={{parentPid.ToString(CultureInfo.InvariantCulture)}}
ZIP_PATH='{{qZip}}'
TARGET_APP='{{qTarget}}'
BACKUP_APP="${TARGET_APP}.backup.$$"
STAGE_DIR="$(mktemp -d "${TMPDIR:-/tmp}/videotexter_update.XXXXXX")"

cleanup() {
    rm -rf "$STAGE_DIR"
}
trap cleanup EXIT

for _ in $(seq 1 120); do
    if ! kill -0 "$PARENT_PID" >/dev/null 2>&1; then
        break
    fi
    sleep 0.25
done

unzip -q "$ZIP_PATH" -d "$STAGE_DIR"
NEW_APP="$STAGE_DIR/VideoTexter.app"
[ -x "$NEW_APP/Contents/MacOS/VideoToText.Avalonia" ] || exit 1
xattr -dr com.apple.quarantine "$NEW_APP" >/dev/null 2>&1 || true

if [ -e "$TARGET_APP" ]; then
    mv "$TARGET_APP" "$BACKUP_APP"
fi

if ! mv "$NEW_APP" "$TARGET_APP"; then
    if [ -e "$BACKUP_APP" ] && [ ! -e "$TARGET_APP" ]; then
        mv "$BACKUP_APP" "$TARGET_APP" || true
    fi
    exit 1
fi

rm -rf "$BACKUP_APP" "$ZIP_PATH"
open "$TARGET_APP"
""";
    }

    public static string BuildWindowsUpdateScript(int parentPid, string zipPath, string targetDir, string exeName = "VideoToText.Avalonia.exe")
    {
        string stageDir = Path.Combine(Path.GetTempPath(), "VideoToTexter", "UpdateStage_" + Guid.NewGuid().ToString("N"));
        return $"""
@echo off
setlocal enableextensions
set PARENT_PID={parentPid.ToString(CultureInfo.InvariantCulture)}
set "ZIP_PATH={zipPath}"
set "TARGET_DIR={targetDir}"
set "STAGE_DIR={stageDir}"
set "EXE_NAME={exeName}"

:waitloop
tasklist /FI "PID eq %PARENT_PID%" 2>NUL | find /I "%PARENT_PID%" >NUL
if %ERRORLEVEL%==0 (
    timeout /t 1 /nobreak >NUL
    goto waitloop
)

if exist "%STAGE_DIR%" rmdir /S /Q "%STAGE_DIR%"
mkdir "%STAGE_DIR%"
powershell -NoProfile -ExecutionPolicy Bypass -Command "Expand-Archive -LiteralPath '%ZIP_PATH%' -DestinationPath '%STAGE_DIR%' -Force"
if errorlevel 1 exit /b 1

if not exist "%STAGE_DIR%\VideoTexter\%EXE_NAME%" exit /b 1
robocopy "%STAGE_DIR%\VideoTexter" "%TARGET_DIR%" /MIR /XF unins*.exe unins*.dat Uninstall.exe /XD Models /R:3 /W:1 >NUL
if errorlevel 8 exit /b 1

rmdir /S /Q "%STAGE_DIR%"
del /F /Q "%ZIP_PATH%" >NUL 2>&1
start "" "%TARGET_DIR%\%EXE_NAME%"
""";
    }

    public static void LaunchUpdaterScript(string scriptContent, bool isMacOS)
    {
        string updateDir = Path.Combine(Path.GetTempPath(), "VideoToTexter", "Updates");
        Directory.CreateDirectory(updateDir);

        if (isMacOS)
        {
            string scriptPath = Path.Combine(updateDir, $"apply_update_{Guid.NewGuid():N}.sh");
            File.WriteAllText(scriptPath, scriptContent.Replace("\r\n", "\n"));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            Process.Start(new ProcessStartInfo("/bin/bash")
            {
                ArgumentList = { "-c", $"nohup '{EscapeBashSingleQuote(scriptPath)}' >/dev/null 2>&1 &" },
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return;
        }

        string cmdPath = Path.Combine(updateDir, $"apply_update_{Guid.NewGuid():N}.cmd");
        File.WriteAllText(cmdPath, scriptContent);
        Process.Start(new ProcessStartInfo("cmd.exe")
        {
            Arguments = $"/c start \"\" /min \"{cmdPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    private static string EscapeBashSingleQuote(string value) => value.Replace("'", "'\"'\"'");
}
