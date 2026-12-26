using System.Text.Json;

namespace Hermes.Core;

/// <summary>
/// What the app's state and services need from the core: requests, fire-and-forget posts, log
/// lines and the core's events. <see cref="HermesCore"/> is the hermesd process; tests use a fake.
/// </summary>
public interface ICoreClient
{
    /// <summary>An event from the core: its name and data.</summary>
    event Action<string, JsonElement>? EventReceived;

    /// <summary>A request and its answer; a <see cref="CoreException"/> when the core answers with an error.</summary>
    Task<T?> Call<T>(string method, object? parameters = null);

    /// <summary>A request whose answer doesn't matter to the caller.</summary>
    Task Call(string method, object? parameters = null);

    /// <summary>A request nobody waits for (failures are only logged by the core).</summary>
    void Post(string method, object? parameters = null);

    /// <summary>Writes a line to core.log with source=app. IDs, counts and errors only.</summary>
    void Log(string text);
}
