using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Dispatching;

namespace Hermes.Core;

/// <summary>An error the core answered a request with.</summary>
public sealed class CoreException(string message) : Exception(message);

/// <summary>
/// Runs hermesd.exe (LibHermes, next to Hermes.exe) and talks to it: one JSON request per
/// line on its stdin, one response or event per line on its stdout. The Windows counterpart
/// of App/Core/CoreBridge.swift. Responses and events are delivered on the UI thread, in the
/// order hermesd wrote them.
/// </summary>
public sealed class HermesCore : ICoreClient
{
    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly DispatcherQueue _ui;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _calls = new();
    private readonly object _writeLock = new();
    private Process? _process;
    private StreamWriter? _input;
    private long _nextId;

    /// <summary>An event from the core: its name and data.</summary>
    public event Action<string, JsonElement>? EventReceived;

    /// <summary>hermesd exited without being asked to; the argument says why, if known.</summary>
    public event Action<string>? Stopped;

    public HermesCore(DispatcherQueue ui) => _ui = ui;

    public void Start()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "hermesd.exe");
        if (!File.Exists(exe))
        {
            throw new FileNotFoundException("hermesd.exe is missing next to Hermes.exe.", exe);
        }
        var info = new ProcessStartInfo(exe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        var process = Process.Start(info) ?? throw new InvalidOperationException("hermesd didn't start.");
        lock (_writeLock)
        {
            _input = process.StandardInput;
            _input.AutoFlush = true;
        }
        Volatile.Write(ref _process, process);
        _ = Task.Run(() => ReadOutput(process));
        _ = Task.Run(() => ReadErrors(process));
    }

    /// <summary>Asks hermesd to finish (closing its input) and waits briefly before ending it.</summary>
    public void Stop()
    {
        var process = Interlocked.Exchange(ref _process, null);
        lock (_writeLock)
        {
            try { _input?.Close(); } catch (IOException) { }
            _input = null;
        }
        if (process is null)
        {
            return;
        }
        // hermesd answers what it already accepted, then exits. Don't hold up quitting for long.
        if (!process.WaitForExit(3000))
        {
            try { process.Kill(); } catch (InvalidOperationException) { }
        }
        process.Dispose();
        FailCalls("The core stopped.");
    }

    public void Restart()
    {
        Stop();
        Start();
    }

    public async Task<T?> Call<T>(string method, object? parameters = null)
    {
        var result = await Send(method, parameters);
        return result.Deserialize<T>(Json);
    }

    public Task Call(string method, object? parameters = null) => Send(method, parameters);

    /// <summary>
    /// Writes a line to core.log with source=app (CoreBridge.log on macOS). Only log what's
    /// safe to keep in a file: IDs, counts and errors, never message text or cookies.
    /// </summary>
    public void Log(string text)
    {
        Debug.WriteLine("app: " + text);
        Post(CoreMethod.Log, new { text });
    }

    /// <summary>A request whose answer doesn't matter (failures are only logged by the core).</summary>
    public void Post(string method, object? parameters = null) => _ = Send(method, parameters).ContinueWith(
        t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);

    private Task<JsonElement> Send(string method, object? parameters)
    {
        var id = Interlocked.Increment(ref _nextId);
        var call = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _calls[id] = call;
        var line = JsonSerializer.Serialize(new { id, method, @params = parameters }, Json);
        lock (_writeLock)
        {
            if (_input is null)
            {
                _calls.TryRemove(id, out _);
                call.SetException(new CoreException("The core isn't running."));
                return call.Task;
            }
            try
            {
                _input.WriteLine(line);
            }
            catch (IOException)
            {
                _calls.TryRemove(id, out _);
                call.SetException(new CoreException("The core isn't running."));
            }
        }
        return call.Task;
    }

    private async Task ReadOutput(Process process)
    {
        try
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                Dispatch(line);
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        // Unexpected unless Stop (or Restart) let go of this process first.
        if (ReferenceEquals(Volatile.Read(ref _process), process))
        {
            var code = process.HasExited ? process.ExitCode.ToString() : "unknown";
            _ui.TryEnqueue(() =>
            {
                FailCalls("The core stopped.");
                Stopped?.Invoke($"hermesd exited (code {code}).");
            });
        }
    }

    private static async Task ReadErrors(Process process)
    {
        try
        {
            while (await process.StandardError.ReadLineAsync() is { } line)
            {
                Debug.WriteLine("hermesd: " + line);
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    private void Dispatch(string line)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(line);
            root = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            Debug.WriteLine("hermesd: unreadable output line");
            return;
        }
        _ui.TryEnqueue(() =>
        {
            var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (type == "response" && root.TryGetProperty("id", out var idValue) &&
                _calls.TryRemove(idValue.GetInt64(), out var call))
            {
                if (root.TryGetProperty("error", out var error) && error.GetString() is { Length: > 0 } message)
                {
                    call.SetException(new CoreException(message));
                }
                else
                {
                    call.SetResult(root.TryGetProperty("result", out var result) ? result : default);
                }
            }
            else if (type == "event" && root.TryGetProperty("event", out var name) && name.GetString() is { } eventName)
            {
                var data = root.TryGetProperty("data", out var d) ? d : default;
                EventReceived?.Invoke(eventName, data);
            }
        });
    }

    private void FailCalls(string message)
    {
        foreach (var id in _calls.Keys)
        {
            if (_calls.TryRemove(id, out var call))
            {
                call.TrySetException(new CoreException(message));
            }
        }
    }

    public static T? Decode<T>(JsonElement data) => data.ValueKind == JsonValueKind.Undefined ? default : data.Deserialize<T>(Json);
}
