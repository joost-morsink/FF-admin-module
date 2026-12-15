using System.Collections.Concurrent;

namespace FfAdmin.Calculator.Core;

/// <summary>
/// Runs a piece of work once for everyone who asks for the same thing at the same time. Requests that arrive on an
/// empty model cache would otherwise all calculate and store the same models.
/// <para>
/// The key identifies the content (the history hash plus what is asked), never a position or a stream, so one
/// request can never be handed another's work. Only work in flight is shared: the entry is removed when the work
/// ends, whether it succeeded (the result is in the model cache by then) or failed (a failure is not remembered, the
/// next request tries again). Everyone waiting on a failed piece of work sees the same exception. The work runs
/// without the cancellation of any one caller: a caller that gives up only stops waiting.
/// </para>
/// It works within one process, which is enough for one instance. Writing to the cache is idempotent, so a second
/// instance doing the same work is only wasteful.
/// </summary>
public sealed class SingleFlight
{
    private readonly ConcurrentDictionary<string, Task> _inFlight = new();

    /// <summary>The number of pieces of work running now.</summary>
    public int Count => _inFlight.Count;

    public async Task<T> Run<T>(string key, Func<Task<T>> work)
    {
        var mine = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_inFlight.GetOrAdd(key, mine.Task) is Task<T> existing && !ReferenceEquals(existing, mine.Task))
            return await existing;

        try
        {
            var result = await work();
            _inFlight.TryRemove(new KeyValuePair<string, Task>(key, mine.Task));
            mine.SetResult(result);
            return result;
        }
        catch (Exception ex)
        {
            _inFlight.TryRemove(new KeyValuePair<string, Task>(key, mine.Task));
            mine.SetException(ex);
            throw;
        }
    }
}
