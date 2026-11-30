using System.Diagnostics;

namespace EdenDeck.Host.Updates;

/// <summary>
/// Keeps the desktop's view of an installed Scanline current: the menu entry that opens game files
/// (scanline.desktop with its MimeType list), the file types freedesktop doesn't define
/// (scanline-mime.xml) and `scanline-app` on PATH. install.sh does the same for a fresh install;
/// this covers installs updated from inside the app. Linux only, and only for a packaged build
/// (the two files ship next to the app binary).
/// </summary>
public static class DesktopIntegration
{
    public const string DesktopFile = "scanline.desktop";
    public const string MimeFile = "scanline-mime.xml";

    /// <summary>Writes what's missing or out of date. Returns true when something changed.</summary>
    public static bool Ensure(string installDir, string home, Func<string, string?>? env = null, bool refreshCaches = true)
    {
        env ??= Environment.GetEnvironmentVariable;
        installDir = installDir.TrimEnd('/');
        var srcDesktop = Path.Combine(installDir, DesktopFile);
        var srcMime = Path.Combine(installDir, MimeFile);
        if (!OperatingSystem.IsLinux() || !File.Exists(srcDesktop) || !File.Exists(srcMime))
        {
            return false;
        }
        var data = env("XDG_DATA_HOME") is { Length: > 0 } x ? x : Path.Combine(home, ".local/share");
        var apps = Path.Combine(data, "applications");
        var mime = Path.Combine(data, "mime");
        var changedApps = false;
        var changedMime = false;
        try
        {
            var desktop = Path.Combine(apps, DesktopFile);
            var wanted = InstalledEntry(File.ReadAllText(srcDesktop), installDir);
            var current = File.Exists(desktop) ? File.ReadAllText(desktop) : null;
            // Never take over a menu entry that belongs to another copy of Scanline.
            var ours = current == null || current.Contains(installDir, StringComparison.Ordinal) ||
                       current.Contains(Path.Combine(Path.GetDirectoryName(installDir) ?? "", "EdenDeck"), StringComparison.Ordinal);
            if (ours && current != wanted)
            {
                Directory.CreateDirectory(apps);
                File.WriteAllText(desktop, wanted);
                changedApps = true;
            }
            var pkg = Path.Combine(mime, "packages", "scanline.xml");
            var xml = File.ReadAllText(srcMime);
            if (ours && (!File.Exists(pkg) || File.ReadAllText(pkg) != xml))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(pkg)!);
                File.WriteAllText(pkg, xml);
                changedMime = true;
            }
            // `scanline-app` next to the installer's `scanline` link.
            var bin = Path.Combine(home, ".local/bin");
            var appLink = Path.Combine(bin, "scanline-app");
            if (ours && File.Exists(Path.Combine(bin, "scanline")) && !File.Exists(appLink) && new FileInfo(appLink).LinkTarget == null &&
                File.Exists(Path.Combine(installDir, "scanline-app")))
            {
                File.CreateSymbolicLink(appLink, Path.Combine(installDir, "scanline-app"));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        if (refreshCaches)
        {
            if (changedMime)
            {
                Run("update-mime-database", mime);
            }
            if (changedApps || changedMime)
            {
                Run("update-desktop-database", apps);
            }
        }
        return changedApps || changedMime;
    }

    /// <summary>
    /// The shipped entry as installed: the desktop's PATH may not include ~/.local/bin, so Exec and
    /// Icon point into the install folder (install.sh writes exactly the same).
    /// </summary>
    public static string InstalledEntry(string shipped, string installDir) =>
        string.Join('\n', shipped.Replace("\r\n", "\n").Split('\n').Select(l =>
            l.StartsWith("Exec=scanline-app", StringComparison.Ordinal) ? $"Exec=\"{installDir}/scanline-app\"{l["Exec=scanline-app".Length..]}"
            : l == "Icon=scanline" ? $"Icon={installDir}/scanline.svg"
            : l));

    private static void Run(string tool, string arg)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(tool, [arg])
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            p?.WaitForExit(5000);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Not installed: the desktop picks the files up on its next cache refresh.
        }
    }
}
