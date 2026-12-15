using System.Diagnostics;
using System.Text;
using System.Threading.Channels;

namespace CSharpStudio.Build;

public sealed class ManagedProcess : IDisposable
{
    readonly Process _process;
    readonly TaskCompletionSource<int> _completed = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    readonly Channel<string> _input = Channel.CreateUnbounded<string>(
        new UnboundedChannelOptions { SingleReader = true }
    );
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
        bool redirectInput = true,
        IDictionary<string, string>? environment = null
    )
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
        if (redirectInput)
            psi.StandardInputEncoding = new UTF8Encoding(false);
        foreach (var a in arguments)
            psi.ArgumentList.Add(a);

        psi.Environment["DOTNET_NOLOGO"] = "1";
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        psi.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        if (environment != null)
            foreach (var kv in environment)
                psi.Environment[kv.Key] = kv.Value;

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
        if (_redirectInput)
            _ = Task.Run(InputLoop);

        _ = Task.Run(async () =>
        {
            try
            {
                await _process.WaitForExitAsync().ConfigureAwait(false);
                await Task.WhenAny(Task.WhenAll(outTask, errTask), Task.Delay(2000))
                    .ConfigureAwait(false);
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
        catch (Exception) { }
    }

    async Task InputLoop()
    {
        try
        {
            await foreach (var text in _input.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                await _process.StandardInput.WriteAsync(text).ConfigureAwait(false);
                await _process.StandardInput.FlushAsync().ConfigureAwait(false);
            }
        }
        catch (Exception)
        { /* process exited */
        }
        finally
        {
            try
            {
                _process.StandardInput.Close();
            }
            catch (Exception) { }
        }
    }

    /// <summary>Queues raw text for stdin (no newline added). Order is preserved.</summary>
    public Task WriteAsync(string text)
    {
        if (_redirectInput)
            _input.Writer.TryWrite(text);
        return Task.CompletedTask;
    }

    public Task WriteLineAsync(string text) => WriteAsync(text + "\n");

    /// <summary>Closes stdin after queued input was written (Ctrl+D).</summary>
    public void CloseInput() => _input.Writer.TryComplete();

    public void Kill()
    {
        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch (Exception) { }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;
        _input.Writer.TryComplete();
        _process.Dispose();
    }
}
