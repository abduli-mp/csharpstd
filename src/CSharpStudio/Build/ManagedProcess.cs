using System.Diagnostics;
using System.Text;

namespace CSharpStudio.Build;

/// <summary>
/// A child process with redirected streams. Output is delivered in raw character chunks (not lines) so
/// prompts such as <c>Console.Write("Name: ")</c> appear immediately. Kill terminates the whole tree.
/// </summary>
public sealed class ManagedProcess : IDisposable
{
    readonly Process _process;
    readonly TaskCompletionSource<int> _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly bool _redirectInput;
    int _disposed;

    ManagedProcess(Process process, bool redirectInput)
    {
        _process = process;
        _redirectInput = redirectInput;
    }

    public Task<int> Completed => _completed.Task;

    public static ManagedProcess Start(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        Action<string>? onOutput,
        bool redirectInput = true)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = redirectInput,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);

        psi.Environment["DOTNET_NOLOGO"] = "1";
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        psi.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var mp = new ManagedProcess(process, redirectInput);
        process.Start();
        mp.Pump(onOutput);
        return mp;
    }

    void Pump(Action<string>? onOutput)
    {
        var outTask = ReadAsync(_process.StandardOutput, onOutput);
        var errTask = ReadAsync(_process.StandardError, onOutput);

        _ = Task.Run(async () =>
        {
            try
            {
                await _process.WaitForExitAsync().ConfigureAwait(false);
                // Give the readers a moment to drain; orphaned grandchildren may keep pipes open.
                await Task.WhenAny(Task.WhenAll(outTask, errTask), Task.Delay(2000)).ConfigureAwait(false);
                _completed.TrySetResult(_process.ExitCode);
            }
            catch (Exception)
            {
                _completed.TrySetResult(-1);
            }
        });
    }

    static async Task ReadAsync(StreamReader reader, Action<string>? onOutput)
    {
        var buffer = new char[4096];
        try
        {
            int n;
            while ((n = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
                onOutput?.Invoke(new string(buffer, 0, n));
        }
        catch (Exception)
        {
            // Stream closed while the process was being killed.
        }
    }

    public async Task WriteLineAsync(string text)
    {
        if (!_redirectInput) return;
        try
        {
            await _process.StandardInput.WriteLineAsync(text).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Process already exited.
        }
    }

    /// <summary>Closes stdin (equivalent to Ctrl+D / Ctrl+Z).</summary>
    public void CloseInput()
    {
        if (!_redirectInput) return;
        try { _process.StandardInput.Close(); } catch (Exception) { }
    }

    public void Kill()
    {
        try
        {
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // Already gone.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _process.Dispose();
    }
}
