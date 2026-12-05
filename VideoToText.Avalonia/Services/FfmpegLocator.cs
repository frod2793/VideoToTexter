using System;
using System.IO;
using Xabe.FFmpeg;

namespace VideoToText.Avalonia.Services;

public static class FfmpegLocator
{
    public static string? ResolveAndConfigure()
    {
        string appDir = AppDomain.CurrentDomain.BaseDirectory;
        if (OperatingSystem.IsWindows())
        {
            string? windowsPath = TryConfigureDirectory(appDir, "ffmpeg.exe", "ffprobe.exe")
                ?? TryConfigureDirectory(Path.Combine(appDir, "ffmpeg"), "ffmpeg.exe", "ffprobe.exe")
                ?? TryConfigureFromPath("ffmpeg.exe", "ffprobe.exe");
            return windowsPath;
        }

        return TryConfigureDirectory(appDir, "ffmpeg", "ffprobe")
            ?? TryConfigureDirectory("/opt/homebrew/bin", "ffmpeg", "ffprobe")
            ?? TryConfigureDirectory("/usr/local/bin", "ffmpeg", "ffprobe")
            ?? TryConfigureFromPath("ffmpeg", "ffprobe");
    }

    private static string? TryConfigureDirectory(string directory, string ffmpegName, string ffprobeName)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return null;

        string ffmpegPath = Path.Combine(directory, ffmpegName);
        string ffprobePath = Path.Combine(directory, ffprobeName);
        if (File.Exists(ffmpegPath) && File.Exists(ffprobePath))
        {
            FFmpeg.SetExecutablesPath(directory);
            return ffmpegPath;
        }
        return null;
    }

    private static string? TryConfigureFromPath(string ffmpegName, string ffprobeName)
    {
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv)) return null;

        foreach (string entry in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = entry.Trim();
            string? resolved = TryConfigureDirectory(trimmed, ffmpegName, ffprobeName);
            if (resolved is not null) return resolved;
        }
        return null;
    }
}
