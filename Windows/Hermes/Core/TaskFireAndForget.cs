namespace Hermes.Core;

/// <summary>For work started without awaiting it.</summary>
public static class TaskFireAndForget
{
    /// <summary>
    /// Lets a task run on its own. If it fails, the exception goes to the app log
    /// (<see cref="App.WriteCrash"/>) instead of being lost.
    /// </summary>
    public static void Forget(this Task task) =>
        _ = task.ContinueWith(t => App.WriteCrash(t.Exception), TaskContinuationOptions.OnlyOnFaulted);
}
