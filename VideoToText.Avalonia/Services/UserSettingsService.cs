using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using VideoToText.Core;

namespace VideoToText.Avalonia.Services;

public sealed class UserSettings
{
    public string OutputPath { get; set; } = string.Empty;
    public string SelectedModel { get; set; } = string.Empty;
    public string Language { get; set; } = "ko";
    public bool TranslateToEnglish { get; set; }
    public int ThreadCount { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
    public bool UseMetalGpu { get; set; }
    public bool UseVad { get; set; }
    public ExportConflictPolicy ConflictPolicy { get; set; } = ExportConflictPolicy.FailPreserveExisting;
    public bool ExportSrt { get; set; } = true;
    public bool ExportTxt { get; set; } = true;
    public bool ExportVtt { get; set; }
    public bool ExportJson { get; set; }
    public string SelectedAudioInputDeviceName { get; set; } = string.Empty;
    public double WindowWidth { get; set; } = 1120;
    public double WindowHeight { get; set; } = 780;
    public bool AutoCheckUpdates { get; set; } = true;
}

public static class UserSettingsService
{
    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string GetDefaultSettingsPath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VideoTexter",
            "settings.json");
    }

    public static string GetDefaultRecordingDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "VideoTexter",
            "Recordings");
    }

    public static UserSettings Load(string? path = null)
    {
        string targetPath = path ?? GetDefaultSettingsPath();
        if (!File.Exists(targetPath))
        {
            return new UserSettings();
        }

        try
        {
            string json = File.ReadAllText(targetPath);
            return JsonSerializer.Deserialize<UserSettings>(json, s_jsonOptions) ?? new UserSettings();
        }
        catch
        {
            return new UserSettings();
        }
    }

    public static void Save(UserSettings settings, string? path = null)
    {
        string targetPath = path ?? GetDefaultSettingsPath();
        string? dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = targetPath + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            string json = JsonSerializer.Serialize(settings, s_jsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }
}
