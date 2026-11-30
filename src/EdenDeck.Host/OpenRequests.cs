namespace EdenDeck.Host;

/// <summary>
/// One Scanline window at a time: a game file opened from the desktop while Scanline already runs
/// is handed to the running app (a small request file in the runtime folder) instead of starting a
/// second copy. The running app registers its pid and picks requests up.
/// </summary>
public sealed class OpenRequests
{
    private readonly string _pidFile;
    private readonly string _dir;
    private readonly int _pid;

    public OpenRequests(string runtimeDir, int? pid = null)
    {
        _pidFile = Path.Combine(runtimeDir, "app.pid");
        _dir = Path.Combine(runtimeDir, "open-requests");
        _pid = pid ?? Environment.ProcessId;
    }

    /// <summary>Checks that a pid is a running copy of this app (not a recycled pid). Replaceable for tests.</summary>
    public Func<int, bool> IsAppRunning { get; init; } = SameExecutable;

    /// <summary>Marks this process as the running app.</summary>
    public void Register()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_pidFile)!);
        File.WriteAllText(_pidFile, _pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Removes the mark when this process quits (only its own).</summary>
    public void Unregister()
    {
        try
        {
            if (RunningPid() == _pid)
            {
                File.Delete(_pidFile);
            }
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Gives the file to an already running app. False when there is none (open it here).</summary>
    public bool HandOff(string path)
    {
        if (RunningPid() is not { } pid || pid == _pid || !IsAppRunning(pid))
        {
            return false;
        }
        Directory.CreateDirectory(_dir);
        var name = $"{DateTime.UtcNow.Ticks:D20}-{_pid}";
        var tmp = Path.Combine(_dir, name + ".tmp");
        File.WriteAllText(tmp, Path.GetFullPath(path));
        File.Move(tmp, Path.Combine(_dir, name));
        return true;
    }

    /// <summary>The newest waiting request (older ones are dropped: the last double-click wins), or null.</summary>
    public string? Take()
    {
        if (!Directory.Exists(_dir))
        {
            return null;
        }
        string? newest = null;
        foreach (var f in Directory.GetFiles(_dir).Where(f => !f.EndsWith(".tmp", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            try
            {
                newest = File.ReadAllText(f).Trim();
                File.Delete(f);
            }
            catch (IOException)
            {
            }
        }
        return string.IsNullOrEmpty(newest) ? null : newest;
    }

    private int? RunningPid()
    {
        try
        {
            return File.Exists(_pidFile) && int.TryParse(File.ReadAllText(_pidFile).Trim(), out var pid) ? pid : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static bool SameExecutable(int pid)
    {
        try
        {
            var exe = new FileInfo($"/proc/{pid}/exe").LinkTarget;
            return exe != null && Path.GetFileName(exe.Replace(" (deleted)", "")) == Path.GetFileName(Environment.ProcessPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
