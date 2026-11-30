using System.Text;
using System.Text.Json;
using EdenDeck.Backends.MelonDs.Tests;
using EdenDeck.Backends.Mgba.Tests;
using EdenDeck.Backends.Pcsx2.Tests;
using EdenDeck.Backends.Rpcs3.Tests;
using EdenDeck.Backends.Xemu.Tests;
using EdenDeck.Core.Library;
using EdenDeck.Host;
using EdenDeck.Host.Updates;
using Xunit;

namespace EdenDeck.Core.Tests;

/// <summary>
/// Opening a game file from outside the library (`scanline launch &lt;path&gt;`, a desktop
/// double-click): the system comes from the extension and the header, as in the library scan.
/// </summary>
public sealed class OpenFileTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "scanline-open-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly Dictionary<string, string> _vars;

    public OpenFileTests()
    {
        Directory.CreateDirectory(_home);
        _vars = new()
        {
            ["HOME"] = _home,
            ["XDG_RUNTIME_DIR"] = Path.Combine(_home, "run"),
        };
    }

    public void Dispose()
    {
        if (Directory.Exists(_home))
        {
            Directory.Delete(_home, recursive: true);
        }
    }

    private AppHost Host() => new(new AppPaths(n => _vars.TryGetValue(n, out var v) ? v : null)) { ScanPads = () => [] };

    private string Write(string relative, byte[] bytes)
    {
        var path = Path.Combine(_home, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-10));  // settled, not a copy in progress
        return path;
    }

    /// <summary>A Switch NSP: a PFS0 container (the title id comes from the [..] in the name without keys).</summary>
    private static byte[] Nsp()
    {
        var b = new byte[0x40];
        Encoding.ASCII.GetBytes("PFS0").CopyTo(b, 0);
        return b;
    }

    private static byte[] Ps3Iso(string titleId, string title) =>
        Rpcs3Tests.Iso(Rpcs3Tests.Sfo(("CATEGORY", "DG"), ("TITLE", title), ("TITLE_ID", titleId), ("APP_VER", "01.00")));

    public static IEnumerable<object[]> Samples =>
    [
        ["Tiny Quest (USA).gba", "mgba", "Game Boy Advance"],
        ["Pocket Hero.gb", "mgba", "Game Boy"],
        ["Pocket Hero DX.gbc", "mgba", "Game Boy Color"],
        ["Star Tiles.nds", "melonds", "Nintendo DS"],
        ["Zephyr Line (USA).iso", "pcsx2", "PlayStation 2"],
        ["Night Castle (USA).iso", "duckstation", "PlayStation"],
        ["Moon Base.iso", "rpcs3", "PlayStation 3"],
        ["Zylo Drift.xiso", "xemu", "Xbox"],
        ["Zylo Drift (redump).iso", "xemu", "Xbox"],
        ["Sky Racers [0100000000020000][v0].nsp", "eden", "Nintendo Switch"],
    ];

    private static byte[] SampleBytes(string name) => name switch
    {
        "Tiny Quest (USA).gba" => MgbaTests.Gba("TINYQUEST", "BTQE"),
        "Pocket Hero.gb" => MgbaTests.Gb("POCKETHERO", color: false),
        "Pocket Hero DX.gbc" => MgbaTests.Gb("POCKETHERODX", color: true),
        "Star Tiles.nds" => MelonDsTests.Rom("STARTILES", "ASTE"),
        "Zephyr Line (USA).iso" => Pcsx2Tests.Iso(),
        "Night Castle (USA).iso" => Pcsx2Tests.Iso("BOOT = cdrom:\\SLUS_000.67;1\r\nTCB = 4\r\n"),
        "Moon Base.iso" => Ps3Iso("BCES00003", "Moon Base"),
        "Zylo Drift.xiso" or "Zylo Drift (redump).iso" => XemuTests.Xiso(0x5A590001, "Zylo Drift"),
        _ => Nsp(),
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void DetectsTheSystemFromExtensionAndHeader(string name, string backend, string system)
    {
        var host = Host();
        var opened = host.OpenFile(Write("Downloads/" + name, SampleBytes(name)));
        Assert.NotNull(opened);
        Assert.Equal(backend, opened!.Game.Base.BackendId);
        Assert.Equal(system, host.SystemOf(opened.Game.Base));
        Assert.Equal(Path.Combine(_home, "Downloads"), opened.Folder);
        Assert.False(opened.FolderInLibrary);
    }

    [Fact]
    public void SameExtensionDifferentSystemsGoByTheHeader()
    {
        // Four systems use .iso: each sample lands on its own backend, a non-game .iso on none.
        var host = Host();
        Assert.Equal("pcsx2", host.OpenFile(Write("a.iso", Pcsx2Tests.Iso()))!.Game.Base.BackendId);
        Assert.Equal("duckstation", host.OpenFile(Write("b.iso", SampleBytes("Night Castle (USA).iso")))!.Game.Base.BackendId);
        Assert.Equal("rpcs3", host.OpenFile(Write("c.iso", SampleBytes("Moon Base.iso")))!.Game.Base.BackendId);
        Assert.Equal("xemu", host.OpenFile(Write("d.iso", SampleBytes("Zylo Drift.xiso")))!.Game.Base.BackendId);
        Assert.Null(host.OpenFile(Write("e.iso", new byte[100 << 10])));
    }

    [Fact]
    public void FilesNoEmulatorPlaysAreRejected()
    {
        var host = Host();
        Assert.Null(host.OpenFile(Write("notes.txt", Encoding.UTF8.GetBytes("hello"))));
        Assert.Null(host.OpenFile(Write("random", new byte[2 << 20])));     // no extension, no known magic
    }

    [Fact]
    public void AFileWithoutItsExtensionIsReadThroughALink()
    {
        // A dump copied without ".nsp": the PFS0 magic says what it is; Eden gets a link named .nsp.
        var host = Host();
        var file = Write("Downloads/Sky Racers [0100000000020000][v0]", [.. Nsp(), .. new byte[2 << 20]]);
        var opened = host.OpenFile(file)!;
        Assert.Equal("eden", opened.Game.Base.BackendId);
        Assert.EndsWith(".nsp", opened.Game.Base.Path);
        Assert.Equal(file, new FileInfo(opened.Game.Base.Path).LinkTarget);
        Assert.Equal(Path.Combine(_home, "Downloads"), opened.Folder);
    }

    [Fact]
    public void APs3GameFolderOrItsEbootOpensTheGame()
    {
        var host = Host();
        var root = Path.Combine(_home, "PS3", "Velvet Run");
        Write("PS3/Velvet Run/PS3_GAME/PARAM.SFO", Rpcs3Tests.Sfo(("CATEGORY", "DG"), ("TITLE", "Velvet Run"), ("TITLE_ID", "BLUS39001")));
        var eboot = Write("PS3/Velvet Run/PS3_GAME/USRDIR/EBOOT.BIN", Encoding.ASCII.GetBytes("SCE"));
        foreach (var path in new[] { root, eboot })
        {
            var opened = host.OpenFile(path)!;
            Assert.Equal("rpcs3", opened.Game.Base.BackendId);
            Assert.Equal("BLUS39001", opened.Game.Base.TitleId);
            Assert.Equal(Path.Combine(_home, "PS3"), opened.Folder);
        }
    }

    [Fact]
    public void UpdatesNextToASwitchGameAreLoadedToo()
    {
        var host = Host();
        var game = Write("Downloads/Sky Racers [0100000000020000][v0].nsp", Nsp());
        Write("Downloads/Sky Racers [0100000000020800][v131072].nsp", Nsp());
        var opened = host.OpenFile(game)!;
        Assert.Single(opened.Game.Updates);
        Assert.Equal(game, opened.Game.Base.Path);
    }

    [Fact]
    public void KnowsWhenTheFolderIsAlreadyInTheLibraryAndCanAddIt()
    {
        var host = Host();
        var gba = Write("Games/GBA/Tiny Quest (USA).gba", MgbaTests.Gba("TINYQUEST", "BTQE"));
        Assert.False(host.OpenFile(gba)!.FolderInLibrary);
        Assert.True(host.AddLibraryFolder(Path.Combine(_home, "Games/GBA")));
        Assert.True(host.OpenFile(gba)!.FolderInLibrary);
        Assert.False(host.AddLibraryFolder(Path.Combine(_home, "Games/GBA")));  // once is enough
        // A recursive library folder above it covers it as well.
        var host2 = Host();
        host2.SaveSettings(host2.Settings with { LibraryFolders = [new LibraryFolder(Path.Combine(_home, "Games"))] });
        Assert.True(host2.FolderScanned(Path.Combine(_home, "Games/GBA")));
        Assert.False(host2.FolderScanned(Path.Combine(_home, "Downloads")));
    }

    [Fact]
    public void AGameOpenedFromTheLibraryKeepsItsLibraryEntry()
    {
        var host = Host();
        Write("Games/Sky Racers [0100000000020000][v0].nsp", Nsp());
        Write("Games/Sky Racers [0100000000020800][v131072].nsp", Nsp());
        host.SaveSettings(host.Settings with { LibraryFolders = [new LibraryFolder(Path.Combine(_home, "Games"))] });
        host.Rescan();
        // Another copy, elsewhere: played from where it is, with the library's update.
        var copy = Write("USB/Sky Racers [0100000000020000][v0].nsp", Nsp());
        var opened = host.OpenFile(copy)!;
        Assert.Equal(copy, opened.Game.Base.Path);
        Assert.Single(opened.Game.Updates);
        Assert.True(host.OpenFile(Path.Combine(_home, "Games/Sky Racers [0100000000020000][v0].nsp"))!.FolderInLibrary);
    }

    [Fact]
    public void AMissingEmulatorBlocksTheLaunchWithWords()
    {
        var host = Host();
        var opened = host.OpenFile(Write("g/Star Tiles.nds", MelonDsTests.Rom("STARTILES", "ASTE")))!;
        var ready = host.CheckReady(opened.Game);
        if (host.MelonDs.Install.Current == null)
        {
            Assert.False(ready.Ready);
            Assert.Contains(ready.Blocking, b => b.Contains("melonDS isn't installed"));
        }
        // melonDS's own BIOS files are optional (FreeBIOS): never a blocker or a warning.
        Assert.DoesNotContain(ready.Blocking.Concat(ready.Warnings), b => b.Contains("BIOS"));
        Assert.Equal("melonds", ready.BackendId);
    }

    [Fact]
    public void MissingSystemFilesAreNamedRequiredOrRecommended()
    {
        var host = Host();
        var ps2 = host.OpenFile(Write("g/Zephyr Line (USA).iso", Pcsx2Tests.Iso()))!;
        Assert.Contains(host.CheckReady(ps2.Game).Blocking, b => b.StartsWith("PS2 BIOS:"));
        var xbox = host.OpenFile(Write("g/Zylo Drift.xiso", XemuTests.Xiso(0x5A590001, "Zylo Drift")))!;
        var x = host.CheckReady(xbox.Game);
        Assert.Contains(x.Blocking, b => b.StartsWith("MCPX boot ROM:"));
        Assert.Contains(x.Warnings, w => w.StartsWith("Hard disk:"));  // only needed for saves
    }

    [Fact]
    public void LibraryJsonHasTheAgreedShape()
    {
        var host = Host();
        Write("Games/Sky Racers [0100000000020000][v0].nsp", Nsp());
        Write("Games/Sky Racers [0100000000020800][v131072].nsp", Nsp());
        Write("Games/Tiny Quest (USA).gba", MgbaTests.Gba("TINYQUEST", "BTQE"));
        host.SaveSettings(host.Settings with { LibraryFolders = [new LibraryFolder(Path.Combine(_home, "Games"))] });
        host.Rescan();
        host.MarkPlayed(host.Library.Single(g => g.Base.BackendId == "mgba"));

        using var doc = JsonDocument.Parse(host.LibraryJson());
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(2, doc.RootElement.GetArrayLength());
        foreach (var g in doc.RootElement.EnumerateArray())
        {
            Assert.Equal(["id", "title", "system", "path", "updates", "dlc", "lastPlayed"], g.EnumerateObject().Select(p => p.Name));
            Assert.Equal(JsonValueKind.String, g.GetProperty("id").ValueKind);
            Assert.Equal(JsonValueKind.Number, g.GetProperty("updates").ValueKind);
            Assert.Equal(JsonValueKind.Number, g.GetProperty("dlc").ValueKind);
            Assert.True(File.Exists(g.GetProperty("path").GetString()));
        }
        var sky = doc.RootElement.EnumerateArray().Single(g => g.GetProperty("id").GetString() == "eden:0100000000020000");
        Assert.Equal("Nintendo Switch", sky.GetProperty("system").GetString());
        Assert.Equal(1, sky.GetProperty("updates").GetInt32());
        Assert.Equal(0, sky.GetProperty("dlc").GetInt32());
        Assert.Equal(JsonValueKind.Null, sky.GetProperty("lastPlayed").ValueKind);
        var gba = doc.RootElement.EnumerateArray().Single(g => g.GetProperty("system").GetString() == "Game Boy Advance");
        Assert.True(DateTimeOffset.TryParse(gba.GetProperty("lastPlayed").GetString(), out var played));
        Assert.True(DateTimeOffset.Now - played < TimeSpan.FromMinutes(1));
        Assert.Equal("[]", new AppHost(new AppPaths(n => n == "HOME" ? Path.Combine(_home, "empty") : null)).LibraryJson());
    }

    [Fact]
    public void ASecondWindowHandsTheFileToTheRunningOne()
    {
        var run = Path.Combine(_home, "run");
        var running = new OpenRequests(run, pid: 100) { IsAppRunning = _ => true };
        var second = new OpenRequests(run, pid: 200) { IsAppRunning = pid => pid == 100 };
        Assert.False(second.HandOff("/games/a.gba"));  // nothing runs yet: open it yourself
        running.Register();
        Assert.True(second.HandOff("/games/a.gba"));
        Assert.True(second.HandOff("/games/b.gba"));
        Assert.Equal("/games/b.gba", running.Take());  // the last double-click wins
        Assert.Null(running.Take());
        // A stale pid (crashed app, reused pid) isn't trusted.
        var stale = new OpenRequests(run, pid: 300) { IsAppRunning = _ => false };
        Assert.False(stale.HandOff("/games/c.gba"));
        running.Unregister();
        Assert.False(File.Exists(Path.Combine(run, "app.pid")));
    }

    [Fact]
    public void TheDesktopEntryAndFileTypesAreInstalledAndKeptCurrent()
    {
        var root = FindRepoRoot();
        var install = Path.Combine(_home, "Applications", "Scanline");
        Directory.CreateDirectory(install);
        foreach (var f in new[] { DesktopIntegration.DesktopFile, DesktopIntegration.MimeFile, "scanline-app" })
        {
            File.Copy(Path.Combine(root, "tools/release", f), Path.Combine(install, f));
        }
        Directory.CreateDirectory(Path.Combine(_home, ".local/bin"));
        File.WriteAllText(Path.Combine(_home, ".local/bin/scanline"), "");
        string? Env(string n) => null;

        Assert.True(DesktopIntegration.Ensure(install, _home, Env, refreshCaches: false));
        var entry = File.ReadAllText(Path.Combine(_home, ".local/share/applications/scanline.desktop"));
        Assert.Contains($"Exec=\"{install}/scanline-app\" %f\n", entry);
        Assert.Contains($"Icon={install}/scanline.svg\n", entry);
        Assert.Contains("MimeType=", entry);
        Assert.Equal(File.ReadAllText(Path.Combine(install, DesktopIntegration.MimeFile)),
            File.ReadAllText(Path.Combine(_home, ".local/share/mime/packages/scanline.xml")));
        Assert.Equal(Path.Combine(install, "scanline-app"), new FileInfo(Path.Combine(_home, ".local/bin/scanline-app")).LinkTarget);
        Assert.False(DesktopIntegration.Ensure(install, _home, Env, refreshCaches: false));  // nothing left to do

        // Another copy of Scanline doesn't take over the menu entry.
        var other = Path.Combine(_home, "portable", "Scanline");
        Directory.CreateDirectory(other);
        File.Copy(Path.Combine(install, DesktopIntegration.DesktopFile), Path.Combine(other, DesktopIntegration.DesktopFile));
        File.Copy(Path.Combine(install, DesktopIntegration.MimeFile), Path.Combine(other, DesktopIntegration.MimeFile));
        Assert.False(DesktopIntegration.Ensure(other, _home, Env, refreshCaches: false));
        Assert.Contains(install, File.ReadAllText(Path.Combine(_home, ".local/share/applications/scanline.desktop")));
    }

    [Fact]
    public void TheShippedDesktopEntryListsAMimeTypeForEveryFormatItRegisters()
    {
        var root = FindRepoRoot();
        var entry = File.ReadAllLines(Path.Combine(root, "tools/release/scanline.desktop"));
        Assert.Contains("Exec=scanline-app %f", entry);
        var listed = entry.Single(l => l.StartsWith("MimeType=")).Split('=', 2)[1].Split(';', StringSplitOptions.RemoveEmptyEntries);
        var xml = System.Xml.Linq.XDocument.Load(Path.Combine(root, "tools/release/scanline-mime.xml"));
        var defined = xml.Descendants().Where(e => e.Name.LocalName == "mime-type").Select(e => e.Attribute("type")!.Value).ToList();
        Assert.NotEmpty(defined);
        Assert.All(defined, t => Assert.Contains(t, listed));
        Assert.All(defined, t => Assert.StartsWith("application/x-", t));
    }

    private static string FindRepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "EdenDeck.sln")))
            {
                return d.FullName;
            }
        }
        throw new DirectoryNotFoundException("repository root");
    }
}
