using System.Collections.ObjectModel;
using System.Text.Json;
using DesktopManager.Models;

namespace DesktopManager.Services;

public sealed class AppDataStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private const int MaxRollingBackups = 8;

    /// <summary>
    /// The shared profile folder for every file the app owns. See <see cref="ResolveDataDirectory"/>
    /// for why this must not rely on SpecialFolder.LocalApplicationData.
    /// </summary>
    public static string SharedDataDirectory { get; } = ResolveDataDirectory();

    public string DataDirectory { get; } = SharedDataDirectory;
    public string DataFile => Path.Combine(DataDirectory, "data.json");

    /// <summary>
    /// Data lives next to the executable, in a plain folder the app owns outright.
    ///
    /// Under %LOCALAPPDATA% the file is subject to several mechanisms that make the bytes the
    /// process reads differ from the bytes on disk: AppContainer sandboxes redirect the folder
    /// into a per-package LocalCache, and this machine's profile also exposes the same file
    /// through a hard link. The symptom was that Explorer-launched instances read a stale
    /// default state while the file on disk still held the user's groups.
    ///
    /// A folder beside the app is free of all of that, so Explorer startup and interactive
    /// startup see exactly the same bytes.
    /// </summary>
    private static string ResolveDataDirectory()
    {
        var baseDirectory = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(baseDirectory))
        {
            var candidate = Path.Combine(baseDirectory, "data");
            if (CanCreateDirectory(candidate)) return candidate;
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            var candidate = Path.Combine(profile, "AppData", "Local", "DesktopManager");
            if (CanCreateDirectory(candidate)) return candidate;
        }

        return Path.Combine(Path.GetTempPath(), "DesktopManager");
    }

    private static bool CanCreateDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void Trace(string message)
    {
        try
        {
            var path = Path.Combine(SharedDataDirectory, "desktop-startup.log");
            Directory.CreateDirectory(SharedDataDirectory);
            File.AppendAllText(path, $"{DateTime.Now:O} {message}{Environment.NewLine}");
        }
        catch { }
    }

    /// <summary>
    /// One-time import of a state saved under the old %LOCALAPPDATA% folder, so users who
    /// already arranged their desktop keep their groups after the data folder moved.
    /// </summary>
    private AppState? ReadLegacyProfile()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(profile)) return null;

        var legacy = Path.Combine(profile, "AppData", "Local", "DesktopManager", "data.json");
        if (!File.Exists(legacy)) return null;

        try
        {
            var state = ReadState(legacy);
            Trace("Migrate: loaded legacy profile");
            return state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace($"Migrate: failed ({ex.GetType().Name})");
            return null;
        }
    }

    private static AppState ReadState(string path)
    {
        var state = JsonSerializer.Deserialize<AppState>(File.ReadAllText(path), JsonOptions)
            ?? throw new JsonException("Expected a desktop configuration object.");
        return Normalize(state);
    }

    public AppState Load()
    {
        Directory.CreateDirectory(DataDirectory);
        bool missing = !File.Exists(DataFile);
        if (!missing)
        {
            try
            {
                // A valid profile can have no groups or assignments and still contain
                // bookmarks, settings, or a deliberately cleared desktop.
                return ReadState(DataFile);
            }
            catch (JsonException ex)
            {
                var preserved = $"{DataFile}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
                File.Copy(DataFile, preserved);
                Trace($"Load: preserved {Path.GetFileName(preserved)} ({ex.GetType().Name})");
            }
        }

        var state = RecoverFromPreservedCopies() ?? (missing ? ReadLegacyProfile() : null)
            ?? Normalize(new AppState());
        WriteState(state);
        return state;
    }

    private static AppState Normalize(AppState state)
    {
        state.CardBackgroundOpacity = Math.Clamp(state.CardBackgroundOpacity, 20, 100);
        state.Bookmarks ??= new ObservableCollection<Bookmark>();
        state.DesktopGroups ??= ["工作常用", "系统工具", "临时收集"];
        var bookmarkGroups = new HashSet<string>(state.DesktopGroups, StringComparer.CurrentCultureIgnoreCase) { "常用网址", "未分组" };
        foreach (var bookmark in state.Bookmarks)
            if (!bookmarkGroups.Contains(bookmark.Group)) bookmark.Group = "未分组";
        state.DesktopAssignments = new Dictionary<string, string>(state.DesktopAssignments ?? [], StringComparer.OrdinalIgnoreCase);
        state.HiddenTaskbarItems ??= [];
        state.LaunchpadFolders = new Dictionary<string, string>(state.LaunchpadFolders ?? [], StringComparer.OrdinalIgnoreCase);
        state.LaunchpadIconSize = Math.Clamp(state.LaunchpadIconSize, 48, 88);
        state.DockSize = Math.Clamp(state.DockSize, 32, 72);
        state.DockPinnedApps = (state.DockPinnedApps ?? []).Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        state.GroupLayouts = new Dictionary<string, DesktopGroupLayout>(state.GroupLayouts ?? [], StringComparer.OrdinalIgnoreCase);
        state.GroupDisplayModes = new Dictionary<string, string>(state.GroupDisplayModes ?? [], StringComparer.OrdinalIgnoreCase);
        state.AutoWallpaperIntervalMinutes = Math.Clamp(state.AutoWallpaperIntervalMinutes, 15, 1440);
        state.AutoWallpaperStyle ??= "风景";
        state.AutoWallpaperCustomQuery ??= "";
        state.BookmarkCardLayout ??= new DesktopGroupLayout { Left = 365, Width = 350, Height = 240 };
        state.SystemInfoCardLayout ??= new DesktopGroupLayout { Left = -1, Top = -1, Width = 320, Height = 250 };
        state.WeatherCity ??= "";
        state.WeatherCardLayout ??= new DesktopGroupLayout { Left = -1, Top = -1, Width = 300, Height = 210 };
        state.CardZOrder ??= [];
        state.TodoItems ??= [];
        state.TodoCardLayout ??= new DesktopGroupLayout { Left = -1, Top = -1, Width = 320, Height = 360 };
        if (!state.TodoCardPreferenceInitialized)
        {
            state.TodoCardEnabled = true;
            state.TodoCardPreferenceInitialized = true;
        }
        return state;
    }

    /// <summary>
    /// Looks for the most recent readable profile backup.
    /// </summary>
    private AppState? RecoverFromPreservedCopies()
    {
        try
        {
            var candidates = Directory.GetFiles(DataDirectory, "snapshot-*.json")
                .Concat(Directory.GetFiles(DataDirectory, "data.json.bak*"))
                .Concat(Directory.GetFiles(DataDirectory, "data.json.backup*"))
                .Where(path => !string.Equals(path, DataFile, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ToArray();

            foreach (var candidate in candidates)
            {
                try
                {
                    var state = ReadState(candidate);
                    Trace($"Recover: using {Path.GetFileName(candidate)}");
                    return state;
                }
                catch (Exception)
                {
                }
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    public void Save(AppState state)
    {
        Directory.CreateDirectory(DataDirectory);

        WriteRollingBackup();
        WriteState(state);
    }

    private void WriteState(AppState state)
    {
        var tempFile = DataFile + ".tmp";
        File.WriteAllText(tempFile, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(tempFile, DataFile, overwrite: true);
    }

    /// <summary>Keeps a short history of good states so a single bad write is recoverable.</summary>
    private void WriteRollingBackup()
    {
        try
        {
            if (!File.Exists(DataFile)) return;
            var stamp = File.GetLastWriteTimeUtc(DataFile).ToLocalTime().ToString("yyyyMMdd-HHmmss");
            var target = Path.Combine(DataDirectory, $"snapshot-{stamp}.json");
            if (File.Exists(target)) return;
            var contents = File.ReadAllBytes(DataFile);
            if (JsonSerializer.Deserialize<AppState>(contents, JsonOptions) is null) return;
            File.WriteAllBytes(target, contents);

            var snapshots = Directory.GetFiles(DataDirectory, "snapshot-*.json")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Skip(MaxRollingBackups)
                .ToArray();
            foreach (var stale in snapshots)
                File.Delete(stale);
        }
        catch (Exception)
        {
            // Backups are best effort and must never block the main save.
        }
    }
}
