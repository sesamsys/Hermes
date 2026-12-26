using System.Text.Json;
using Hermes.Core;

namespace Hermes.Tests.Support;

/// <summary>A core that answers from a table and records what it was asked.</summary>
internal sealed class FakeCore : ICoreClient
{
    private readonly Dictionary<string, Func<object?>> _answers = [];

    public event Action<string, JsonElement>? EventReceived;

    /// <summary>Every request, in order: its method and its parameters as JSON.</summary>
    public List<(string Method, string Params)> Requests { get; } = [];

    public List<string> Logs { get; } = [];

    public int Count(string method) => Requests.Count(r => r.Method == method);

    /// <summary>What the method answers with (any object that serializes to the reply's JSON).</summary>
    public void Answer(string method, object? result) => _answers[method] = () => result;

    public void Fail(string method, string message) => _answers[method] = () => throw new CoreException(message);

    /// <summary>Delivers an event as hermesd would.</summary>
    public void Raise(string name, object data) =>
        EventReceived?.Invoke(name, JsonSerializer.SerializeToElement(data));

    public Task<T?> Call<T>(string method, object? parameters = null)
    {
        try
        {
            var result = Record(method, parameters);
            return Task.FromResult(result is null ? default : JsonSerializer.SerializeToElement(result).Deserialize<T>());
        }
        catch (CoreException e)
        {
            return Task.FromException<T?>(e);
        }
    }

    public Task Call(string method, object? parameters = null)
    {
        try
        {
            Record(method, parameters);
            return Task.CompletedTask;
        }
        catch (CoreException e)
        {
            return Task.FromException(e);
        }
    }

    public void Post(string method, object? parameters = null) => Record(method, parameters);

    public void Log(string text) => Logs.Add(text);

    private object? Record(string method, object? parameters)
    {
        Requests.Add((method, JsonSerializer.Serialize(parameters)));
        return _answers.TryGetValue(method, out var answer) ? answer() : null;
    }
}
