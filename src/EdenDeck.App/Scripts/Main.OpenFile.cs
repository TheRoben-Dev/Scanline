using EdenDeck.App.Screens;
using EdenDeck.App.Ui;
using EdenDeck.Core.Library;
using EdenDeck.Host;
using Godot;

namespace EdenDeck.App;

/// <summary>
/// Game files opened from the desktop (`scanline-app &lt;path&gt;`, a file manager double-click):
/// identified like the library scan does, checked for a missing emulator or system files (shown
/// here, never downloaded), played, and then the player may add the game's folder to the library.
/// </summary>
public partial class Main
{
    private OpenRequests? _openRequests;
    private double _openPollAt;

    /// <summary>Development runs (smoke test, renderers) and non-Linux systems never take or hand over game files.</summary>
    private static bool ToolRun() =>
        !OperatingSystem.IsLinux() ||  // opening files from the desktop is a Linux feature; Windows is unchanged
        OS.GetCmdlineUserArgs().Any(a => a == "--smoke" || a.StartsWith("--render-", StringComparison.Ordinal));

    /// <summary>The game file (or PS3 game folder) the app was started with, or null.</summary>
    private static string? OpenedPathArg()
    {
        if (ToolRun())
        {
            return null;
        }
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            var path = a.StartsWith("file://", StringComparison.Ordinal) ? Uri.UnescapeDataString(new Uri(a).LocalPath) : a;
            if (!path.StartsWith('-') && (File.Exists(path) || Directory.Exists(path)))
            {
                return Path.GetFullPath(path);
            }
        }
        return null;
    }

    /// <summary>The app's arguments without the opened game file, so a restart doesn't start the game again.</summary>
    private static string[] RestartArgs()
    {
        var opened = OpenedPathArg();
        return OS.GetCmdlineUserArgs().Where(a => opened == null || a.StartsWith('-') || Path.GetFullPath(a.Replace("file://", "")) != opened).ToArray();
    }

    private string? TakeOpenRequest()
    {
        try
        {
            return _openRequests?.Take();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"open file: couldn't read a request: {e.Message}");
            return null;
        }
    }

    /// <summary>Identifies a game file and plays it, explaining anything that has to be set up first.</summary>
    public void OpenGameFile(string path)
    {
        if (Host is not { } host || GameRunning)
        {
            return;
        }
        AppLog.Info($"open file {path}");
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        Busy($"Opening {name}…", (_, _) => Task.FromResult(host.OpenFile(path)), opened =>
        {
            if (opened == null)
            {
                Feedback.Play(Cue.Error);
                Push(new ChoicePage(
                    $"Scanline can't play {name}.\n\nNone of its emulators opens this kind of file. Scanline plays Switch, Game Boy, Game Boy Color, Game Boy Advance, Nintendo DS, PlayStation 1, 2 and 3 and Xbox games.",
                    ("OK", () => { })));
                return;
            }
            Play(opened);
        }, cancellable: false);
    }

    private void Play(OpenedGame opened)
    {
        var game = opened.Game;
        var ready = Host!.CheckReady(game);
        var emulators = ("Go to Emulators", (Action)(() => OpenEmulators(ready)));
        if (!ready.Ready)
        {
            Feedback.Play(Cue.Error);
            Push(new ChoicePage(
                $"{game.Base.Title} can't start yet.\n\n• {string.Join("\n• ", ready.Blocking)}\n\nScanline never downloads emulator system files or games: use your own.",
                emulators, ("Not now", () => { })));
            return;
        }
        Action? after = opened.FolderInLibrary ? null : () => OfferAddFolder(opened.Folder);
        if (ready.Warnings.Count > 0)
        {
            Push(new ChoicePage(
                $"{game.Base.Title} may not start.\n\n• {string.Join("\n• ", ready.Warnings)}",
                ("Play anyway", () => Launch(game, after)), emulators, ("Not now", () => { })));
            return;
        }
        Launch(game, after);
    }

    /// <summary>After playing a game from outside the library: offer its folder (once per game played).</summary>
    private void OfferAddFolder(string folder)
    {
        if (Host is not { } host || host.FolderScanned(folder))
        {
            return;
        }
        Push(new ChoicePage(
            $"Add this folder to your library?\n\n{folder}\n\nIts games then show up in your library with the rest.",
            ("Add folder", () =>
            {
                if (host.AddLibraryFolder(folder))
                {
                    Busy("Scanning library…", (_, ct) => Task.FromResult(host.Rescan(ct)), games =>
                    {
                        Success($"Folder added. {games.Count} games.");
                        foreach (var s in _stack)
                        {
                            s.Rebuild();
                        }
                        UpdateChrome();
                    });
                }
            }),
            ("Not now", () => { })));
    }

    /// <summary>Emulators tab, on the part that fixes what's missing.</summary>
    private void OpenEmulators(LaunchReadiness ready)
    {
        var installed = Host!.Backend(ready.BackendId).Install.Current != null;
        var section = ready.BackendId switch
        {
            "eden" when installed => "Keys and firmware",
            "eden" => "Eden (Switch)",
            "mgba" => "mGBA (Game Boy Advance)",
            "rpcs3" => "RPCS3 (PlayStation 3)",
            "pcsx2" => "PCSX2 (PlayStation 2)",
            "duckstation" => "DuckStation (PlayStation)",
            "xemu" => "xemu (Xbox)",
            "melonds" => "melonDS (Nintendo DS)",
            _ => null,
        };
        SwitchTab(1, new EdenScreen { StartIn = section });
    }
}
