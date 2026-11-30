using System.Text;
using System.Text.Json;
using EdenDeck.Core;
using EdenDeck.Core.Backends;
using EdenDeck.Core.Library;

namespace EdenDeck.Host;

/// <summary>A game file opened from outside the library (a desktop double-click, `scanline launch &lt;path&gt;`).</summary>
/// <param name="Game">The game, with any update/DLC files the library (or the file's own folder) has for it.</param>
/// <param name="Folder">The folder holding the game: what "add its folder to the library" adds.</param>
/// <param name="FolderInLibrary">The folder is already scanned (a library folder, inside one, or an emulator's own).</param>
public sealed record OpenedGame(LibraryGame Game, string Folder, bool FolderInLibrary);

/// <summary>What stops a game from starting (Blocking) or may stop it (Warnings), in words for the player.</summary>
public sealed record LaunchReadiness(string BackendId, IReadOnlyList<string> Blocking, IReadOnlyList<string> Warnings)
{
    public bool Ready => Blocking.Count == 0;
}

public sealed partial class AppHost
{
    /// <summary>Where links for files opened without their extension go (see <see cref="LibraryService.Identify"/>).</summary>
    private string OpenedLinkDir => Path.Combine(Paths.Runtime, "opened");

    /// <summary>
    /// Identifies a game file (or PS3 game folder) from its extension and header, the way the library
    /// scan does, whether or not it's in the library. Null when no backend plays it.
    /// </summary>
    public OpenedGame? OpenFile(string path)
    {
        var full = Path.GetFullPath(path);
        var entry = LibraryService.Identify(full, OpenedLinkDir);
        if (entry == null)
        {
            return null;
        }
        // The game's own folder: a PS3 game is a folder, so the one around it; a file opened
        // through an extension link, the real file's.
        var folder = Directory.Exists(entry.Path) ? Path.GetDirectoryName(entry.Path.TrimEnd('/'))!
            : entry.Path.StartsWith(OpenedLinkDir + "/", StringComparison.Ordinal) ? Path.GetDirectoryName(full)!
            : Path.GetDirectoryName(entry.Path)!;
        var inLibrary = FolderScanned(folder);
        var real = PathUtil.RealPath(entry.Path);
        // Same game in the library: same file, or another copy of it (keeps its updates and DLC).
        var known = Library.FirstOrDefault(g => PathUtil.RealPath(g.Base.Path) == real)
                    ?? Library.FirstOrDefault(g => g.GameId == entry.GameId && !string.IsNullOrEmpty(entry.TitleId));
        if (known != null)
        {
            return new OpenedGame(PathUtil.RealPath(known.Base.Path) == real ? known : known with { Base = entry }, folder, inLibrary);
        }
        return new OpenedGame(WithAddOnsFrom(folder, entry), folder, inLibrary);
    }

    /// <summary>A Switch game outside the library: updates and DLC lying next to it are loaded too.</summary>
    private LibraryGame WithAddOnsFrom(string folder, GameEntry entry)
    {
        if (entry.BackendId != Eden.Id || string.IsNullOrEmpty(entry.TitleId))
        {
            return new LibraryGame(entry, [], []);
        }
        try
        {
            // A separate scanner, so the library's own "still copying" and "misnamed" results stay as they are.
            var here = new LibraryService(Backends).Scan([new LibraryFolder(folder, Recursive: false)])
                .FirstOrDefault(g => g.GameId == entry.GameId);
            return new LibraryGame(entry, here?.Updates ?? [], here?.Dlc ?? []);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new LibraryGame(entry, [], []);
        }
    }

    /// <summary>True when a scan already covers this folder.</summary>
    public bool FolderScanned(string folder)
    {
        var real = PathUtil.RealPath(folder).TrimEnd('/');
        var own = Backends.SelectMany(b => b.Library.OwnFolders).Select(f => new LibraryFolder(f));
        return Settings.LibraryFolders.Concat(own).Where(f => Directory.Exists(f.Path)).Any(f =>
        {
            var root = PathUtil.RealPath(f.Path).TrimEnd('/');
            return real == root || f.Recursive && real.StartsWith(root + "/", StringComparison.Ordinal);
        });
    }

    /// <summary>Adds a library folder (no-op when a scan already covers it). Rescan afterwards.</summary>
    public bool AddLibraryFolder(string folder)
    {
        var full = Path.GetFullPath(folder);
        if (!Directory.Exists(full) || FolderScanned(full))
        {
            return false;
        }
        SaveSettings(Settings with { LibraryFolders = [.. Settings.LibraryFolders, new LibraryFolder(full)] });
        return true;
    }

    /// <summary>
    /// Checks what the game's emulator needs before it can start: the emulator itself and the
    /// player's own system files (keys, firmware, BIOS). Scanline never downloads those.
    /// </summary>
    public LaunchReadiness CheckReady(LibraryGame game)
    {
        var backend = Backend(game.Base.BackendId);
        var blocking = new List<string>();
        var warnings = new List<string>();
        if (backend.Install.Current == null)
        {
            blocking.Add($"{backend.DisplayName} isn't installed yet. Scanline can install it for you under Emulators.");
        }
        // A game with its own key set doesn't use the default keys.
        var ownKeySet = backend.Id == Eden.Id && Profiles.Get(game.GameId).KeySet != null;
        foreach (var s in backend.SystemFiles?.Status() ?? [])
        {
            if (s.Present || s.Need == SystemFileNeed.Optional || ownKeySet && s.Kind == "prod.keys")
            {
                continue;
            }
            var line = $"{s.Kind}: {s.Detail}";
            (s.Need == SystemFileNeed.Required ? blocking : warnings).Add(line);
        }
        return new LaunchReadiness(backend.Id, blocking, warnings);
    }

    /// <summary>"Nintendo Switch", "Game Boy Color"... (mGBA plays three systems).</summary>
    public string SystemOf(GameEntry e) =>
        e.BackendId == EdenDeck.Backends.Mgba.MgbaBackend.BackendId ? EdenDeck.Backends.Mgba.MgbaBackend.SystemOf(e.TitleId) : Backend(e.BackendId).SystemName;

    /// <summary>
    /// The library as JSON for other tools: [{ id, title, system, path, updates, dlc, lastPlayed }],
    /// lastPlayed as ISO 8601 or null. Reads the cached library; nothing is scanned or downloaded.
    /// </summary>
    public string LibraryJson()
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartArray();
            foreach (var g in Library)
            {
                w.WriteStartObject();
                w.WriteString("id", g.GameId);
                w.WriteString("title", g.Base.Title);
                w.WriteString("system", Backends.Any(b => b.Id == g.Base.BackendId) ? SystemOf(g.Base) : g.Base.BackendId);
                w.WriteString("path", g.Base.Path);
                w.WriteNumber("updates", g.Updates.Count);
                w.WriteNumber("dlc", g.Dlc.Count);
                if (Profiles.All.TryGetValue(g.GameId, out var p) && p.LastPlayed is { } played)
                {
                    w.WriteString("lastPlayed", played.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
                }
                else
                {
                    w.WriteNull("lastPlayed");
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
