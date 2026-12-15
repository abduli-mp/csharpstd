using System.Net.Http;
using System.Text;
using System.Text.Json;
using CSharpStudio.Models;

namespace CSharpStudio.Build;

public sealed record BuildResult(
    bool Success,
    int ExitCode,
    IReadOnlyList<LocationItem> Diagnostics
);

public sealed record RunTarget(string TargetPath, string OutputType)
{
    public bool IsExecutable => OutputType is "Exe" or "WinExe";
}

/// <summary>Thin wrapper around the .NET SDK command line: new, build, run target discovery, NuGet.</summary>
public sealed class DotnetService
{
    static readonly HttpClient Http = new();

    public static string PrivateSdkDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CSharpStudio",
            "dotnet"
        );

    public DotnetService() => Executable = ResolveExecutable();

    public string Executable { get; private set; }

    public void RefreshExecutable() => Executable = ResolveExecutable();

    static string ResolveExecutable()
    {
        var exe = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        var candidates = new List<string>();

        candidates.Add(Path.Combine(PrivateSdkDirectory, exe));

        var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrEmpty(root))
            candidates.Add(Path.Combine(root, exe));

        if (OperatingSystem.IsWindows())
        {
            candidates.Add(
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "dotnet",
                    exe
                )
            );
        }
        else
        {
            candidates.Add("/usr/lib64/dotnet/dotnet");
            candidates.Add("/usr/lib/dotnet/dotnet");
            candidates.Add("/usr/share/dotnet/dotnet");
            candidates.Add(
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".dotnet",
                    "dotnet"
                )
            );
        }

        foreach (var c in candidates)
            if (File.Exists(c))
                return c;

        return "dotnet";
    }

    /// <summary>Installs a .NET SDK into the IDE's private SDK directory.</summary>
    public async Task<bool> InstallSdkAsync(
        string channel,
        Action<string> output,
        CancellationToken ct
    )
    {
        try
        {
            var dir = PrivateSdkDirectory;
            Directory.CreateDirectory(dir);

            var windows = OperatingSystem.IsWindows();
            var script = Path.Combine(
                Path.GetTempPath(),
                windows ? "dotnet-install.ps1" : "dotnet-install.sh"
            );

            output("Downloading the dotnet-install script...\n");

            var url = windows
                ? "https://dot.net/v1/dotnet-install.ps1"
                : "https://dot.net/v1/dotnet-install.sh";

            await File.WriteAllBytesAsync(script, await Http.GetByteArrayAsync(url, ct), ct);

            var (file, args) = windows
                ? (
                    "powershell",
                    new[]
                    {
                        "-NoProfile",
                        "-ExecutionPolicy",
                        "Bypass",
                        "-File",
                        script,
                        "-Channel",
                        channel,
                        "-InstallDir",
                        dir,
                        "-NoPath",
                    }
                )
                : (
                    "bash",
                    new[] { script, "--channel", channel, "--install-dir", dir, "--no-path" }
                );

            using var mp = ManagedProcess.Start(
                file,
                args,
                Path.GetTempPath(),
                output,
                redirectInput: false
            );

            using var reg = ct.Register(mp.Kill);

            var code = await mp.Completed.ConfigureAwait(false);

            RefreshExecutable();

            return code == 0 && File.Exists(Path.Combine(dir, windows ? "dotnet.exe" : "dotnet"));
        }
        catch (Exception ex)
        {
            output("SDK installation failed: " + ex.Message + "\n");
            return false;
        }
    }

    /// <summary>Runs a dotnet command and returns its combined output. Stdin is not redirected.</summary>
    public async Task<(int ExitCode, string Output)> CaptureAsync(
        string workingDirectory,
        IEnumerable<string> args,
        CancellationToken ct = default
    )
    {
        var sb = new StringBuilder();
        var gate = new object();

        try
        {
            using var mp = ManagedProcess.Start(
                Executable,
                args,
                workingDirectory,
                s =>
                {
                    lock (gate)
                        sb.Append(s);
                },
                redirectInput: false
            );

            using var reg = ct.Register(mp.Kill);

            var code = await mp.Completed.ConfigureAwait(false);

            lock (gate)
                return (code, sb.ToString());
        }
        catch (Exception ex)
        {
            return (-1, "Could not start the dotnet CLI: " + ex.Message);
        }
    }

    public async Task<string?> DetectSdkAsync()
    {
        var (code, output) = await CaptureAsync(
                Environment.CurrentDirectory,
                new[] { "--list-sdks" }
            )
            .ConfigureAwait(false);

        if (code != 0)
            return null;

        var last = output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault();

        if (last is null)
            return null;

        var space = last.IndexOf(' ');
        return space > 0 ? last[..space] : last;
    }

    public async Task<string?> CreateConsoleProjectAsync(
        string name,
        string parentDirectory,
        Action<string> output,
        CancellationToken ct
    )
    {
        var dir = Path.Combine(parentDirectory, name);

        var code = await RunToolAsync(
                parentDirectory,
                new[] { "new", "console", "-n", name, "-o", dir },
                output,
                ct
            )
            .ConfigureAwait(false);

        var csproj = Path.Combine(dir, name + ".csproj");

        return code == 0 && File.Exists(csproj) ? csproj : null;
    }

    /// <summary>Runs a dotnet command, streaming its output; returns the exit code.</summary>
    public async Task<int> RunToolAsync(
        string workingDirectory,
        IEnumerable<string> args,
        Action<string> output,
        CancellationToken ct
    )
    {
        try
        {
            using var mp = ManagedProcess.Start(
                Executable,
                args,
                workingDirectory,
                output,
                redirectInput: false
            );

            using var reg = ct.Register(mp.Kill);

            return await mp.Completed.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            output("Could not start the dotnet CLI: " + ex.Message + "\n");
            return -1;
        }
    }

    public async Task<BuildResult> BuildAsync(
        string target,
        string configuration,
        Action<string> output,
        CancellationToken ct
    )
    {
        var diagnostics = new List<LocationItem>();
        var seen = new HashSet<string>();
        var gate = new object();
        var buffer = "";

        void Consume(string line)
        {
            var d = BuildOutputParser.TryParse(line);
            if (d is null)
                return;

            if (seen.Add($"{d.FilePath}|{d.Line}|{d.Column}|{d.Code}|{d.Message}"))
                diagnostics.Add(d);
        }

        void OnChunk(string chunk)
        {
            output(chunk);

            lock (gate)
            {
                buffer += chunk;

                int i;
                while ((i = buffer.IndexOf('\n')) >= 0)
                {
                    Consume(buffer[..i].TrimEnd('\r'));
                    buffer = buffer[(i + 1)..];
                }
            }
        }

        var args = new[]
        {
            "build",
            target,
            "-c",
            configuration,
            "--nologo",
            "-v",
            "minimal",
            "-clp:NoSummary",
            "-nodeReuse:false",
        };

        var workDir = Path.GetDirectoryName(Path.GetFullPath(target))
            ?? Environment.CurrentDirectory;

        int exit;

        try
        {
            using var mp = ManagedProcess.Start(
                Executable,
                args,
                workDir,
                OnChunk,
                redirectInput: false
            );

            using var reg = ct.Register(mp.Kill);

            exit = await mp.Completed.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            output("Could not start the dotnet CLI: " + ex.Message + "\n");
            return new BuildResult(false, -1, diagnostics);
        }

        lock (gate)
        {
            if (buffer.Length > 0)
                Consume(buffer.TrimEnd('\r', '\n'));

            return new BuildResult(exit == 0, exit, diagnostics.ToList());
        }
    }

    /// <summary>Asks MSBuild where the built output lives (requires SDK 8+). Null if it cannot be determined.</summary>
    public async Task<RunTarget?> GetRunTargetAsync(
        string projectFile,
        string configuration,
        CancellationToken ct = default
    )
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(projectFile))!;

        var (code, text) = await CaptureAsync(
                dir,
                new[]
                {
                    "msbuild",
                    projectFile,
                    "-nologo",
                    "-nodeReuse:false",
                    "-getProperty:TargetPath,OutputType",
                    $"-p:Configuration={configuration}",
                },
                ct
            )
            .ConfigureAwait(false);

        if (code != 0)
            return null;

        try
        {
            var start = text.IndexOf('{');
            if (start < 0)
                return null;

            using var doc = JsonDocument.Parse(text[start..]);

            var props = doc.RootElement.GetProperty("Properties");
            var path = props.GetProperty("TargetPath").GetString();
            var type = props.GetProperty("OutputType").GetString() ?? "";

            return string.IsNullOrWhiteSpace(path) ? null : new RunTarget(path, type);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Stops MSBuild / compiler server processes so the IDE leaves nothing resident.</summary>
    public void ShutdownBuildServers()
    {
        try
        {
            var mp = ManagedProcess.Start(
                Executable,
                new[] { "build-server", "shutdown" },
                Environment.CurrentDirectory,
                null,
                redirectInput: false
            );

            _ = mp.Completed.ContinueWith(_ => mp.Dispose());
        }
        catch (Exception)
        {
            // Nothing to shut down.
        }
    }
}
