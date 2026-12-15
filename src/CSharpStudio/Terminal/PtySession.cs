using CSharpStudio.Build;

namespace CSharpStudio.Terminal;

/// <summary>
/// Runs a command inside a real pseudo-terminal by going through util-linux "script".
/// The child sees a TTY, so colors, ReadKey, Console.Clear, Ctrl+C and full-screen programs work.
/// </summary>
public sealed class PtySession : IDisposable
{
    static readonly string? ScriptPath = FindScript();
    readonly ManagedProcess _process;

    PtySession(ManagedProcess process) => _process = process;

    public static bool IsSupported => OperatingSystem.IsLinux() && ScriptPath != null;

    public Task<int> Completed => _process.Completed;

    public static PtySession Start(
        string workingDirectory,
        string file,
        IEnumerable<string> args,
        int cols,
        int rows,
        Action<string> onOutput
    )
    {
        var command =
            $"stty rows {rows} cols {cols} 2>/dev/null; exec {Quote(file)}"
            + string.Concat(args.Select(a => " " + Quote(a)));
        var env = new Dictionary<string, string>
        {
            ["TERM"] = "xterm-256color",
            ["COLORTERM"] = "truecolor",
            ["LINES"] = rows.ToString(),
            ["COLUMNS"] = cols.ToString(),
        };
        var process = ManagedProcess.Start(
            ScriptPath!,
            new[] { "-q", "-e", "-f", "-c", command, "/dev/null" },
            workingDirectory,
            onOutput,
            redirectInput: true,
            env
        );
        return new PtySession(process);
    }

    public void Write(string text) => _ = _process.WriteAsync(text);

    public void Kill() => _process.Kill();

    public void Dispose() => _process.Dispose();

    static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    static string? FindScript()
    {
        foreach (var p in new[] { "/usr/bin/script", "/bin/script", "/usr/local/bin/script" })
            if (File.Exists(p))
                return p;
        return null;
    }
}
