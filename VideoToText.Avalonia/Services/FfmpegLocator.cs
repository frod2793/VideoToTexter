using System;
using System.IO;
using Xabe.FFmpeg;

namespace VideoToText.Avalonia.Services;

public static class FfmpegLocator
{
    public static string? ResolveAndConfigure()
    {
        string appDir = AppDomain.CurrentDomain.BaseDirectory;
        string embeddedFfmpeg = Path.Combine(appDir, "ffmpeg");
        string embeddedFfprobe = Path.Combine(appDir, "ffprobe");

        if (File.Exists(embeddedFfmpeg) && File.Exists(embeddedFfprobe))
        {
            FFmpeg.SetExecutablesPath(appDir);
            return embeddedFfmpeg;
        }

        const string homebrewPath = "/opt/homebrew/bin";
        string homebrewFfmpeg = Path.Combine(homebrewPath, "ffmpeg");
        if (File.Exists(homebrewFfmpeg))
        {
            FFmpeg.SetExecutablesPath(homebrewPath);
            return homebrewFfmpeg;
        }

        const string localBinPath = "/usr/local/bin";
        string localBinFfmpeg = Path.Combine(localBinPath, "ffmpeg");
        if (File.Exists(localBinFfmpeg))
        {
            FFmpeg.SetExecutablesPath(localBinPath);
            return localBinFfmpeg;
        }

        return null;
    }
}
