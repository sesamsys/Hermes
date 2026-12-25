using System.Text.Json;
using Velopack;
using Velopack.Sources;

namespace Hermes.Core;

/// <summary>
/// Updates, like Sparkle on macOS: the Windows releases on GitHub (sesamsys/Hermes, tagged
/// windows-v…, made by Windows/release.ps1) are checked at launch and once a day; a newer one is
/// offered with its notes, and installed (downloading only what changed) on Install and Relaunch.
/// A skipped version isn't offered again. Only an installed Hermes updates: a build folder's doesn't.
/// </summary>
public sealed class Updater(HermesCore core)
{
    public const string Repository = "https://github.com/sesamsys/Hermes";
    private static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);
    private static readonly string SettingsFile = Path.Combine(AppData.Folder, "windows-updates.json");

    private readonly HermesCore _core = core;
    private readonly UpdateManager _manager = new(new GithubSource(Repository, null, false));
    private Settings _settings = LoadSettings();

    private sealed class Settings
    {
        public string? SkippedVersion { get; set; }
        public DateTimeOffset LastCheck { get; set; }
    }

    /// <summary>Hermes was installed (by its installer), so it can update itself.</summary>
    public bool CanUpdate => _manager.IsInstalled;

    /// <summary>This version ("0.1.0"; the build's own when not installed).</summary>
    public string CurrentVersion => _manager.CurrentVersion?.ToString() ??
        typeof(Updater).Assembly.GetName().Version?.ToString(3) ?? "?";

    /// <summary>A newer release found by a check in the background (not one that was skipped).</summary>
    public event Action<UpdateInfo>? UpdateFound;

    /// <summary>Checks now if the last check was a day ago, then once a day.</summary>
    public async Task CheckPeriodically()
    {
        if (!CanUpdate)
        {
            return;
        }
        while (true)
        {
            var due = _settings.LastCheck + CheckEvery - DateTimeOffset.Now;
            // A moment after launch, so connecting and loading the chats come first.
            await Task.Delay(due > TimeSpan.FromSeconds(20) ? due : TimeSpan.FromSeconds(20));
            if (await Check() is { } update && update.TargetFullRelease.Version.ToString() != _settings.SkippedVersion)
            {
                UpdateFound?.Invoke(update);
            }
        }
    }

    /// <summary>The newer release, if there's one (null if not, or the check failed: logged).</summary>
    public async Task<UpdateInfo?> Check()
    {
        if (!CanUpdate)
        {
            return null;
        }
        try
        {
            var update = await _manager.CheckForUpdatesAsync();
            _settings.LastCheck = DateTimeOffset.Now;
            SaveSettings();
            _core.Log($"Windows: checked for updates: {(update is null ? "none" : update.TargetFullRelease.Version.ToString())} (this is {CurrentVersion})");
            return update;
        }
        catch (Exception e)
        {
            _core.Log("Windows: checking for updates failed: " + e.Message);
            return null;
        }
    }

    public void Skip(UpdateInfo update)
    {
        _settings.SkippedVersion = update.TargetFullRelease.Version.ToString();
        SaveSettings();
    }

    /// <summary>Downloads the update (progress in percent), then installs it and restarts Hermes.</summary>
    public async Task Install(UpdateInfo update, Action<int> progress)
    {
        _core.Log($"Windows: installing update {update.TargetFullRelease.Version}");
        await _manager.DownloadUpdatesAsync(update, progress);
        _manager.ApplyUpdatesAndRestart(update.TargetFullRelease);
    }

    private static Settings LoadSettings()
    {
        try
        {
            return File.Exists(SettingsFile) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile)) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    private void SaveSettings()
    {
        try
        {
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(_settings));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _core.Log("Windows: saving update settings failed: " + e.Message);
        }
    }
}
