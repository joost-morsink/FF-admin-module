namespace FfAdmin.Calculator.Test.Infrastructure;

/// <summary>
/// An in-memory event repository whose <see cref="StoredCount"/> equals <see cref="Count"/>, like a real store.
/// (The repository used by the older tests has StoredCount = 0, which makes every cache path unreachable.)
/// <see cref="WithCount"/> exposes a shorter prefix of the same events, to simulate a log that grows over time.
/// </summary>
public sealed class ArrayRepository(Event[] events, int count) : IEventRepository
{
    public ArrayRepository(Event[] events) : this(events, events.Length) { }

    public ArrayRepository WithCount(int newCount)
        => new(events, Math.Clamp(newCount, 0, events.Length));

    public ValueTask<int> StoredCount() => new(count);
    public ValueTask<int> Count() => new(count);

    public ValueTask<Event[]> GetEvents(int start, int? take)
    {
        if (start >= count)
            return new(Array.Empty<Event>());
        var n = Math.Min(take ?? int.MaxValue, count - start);
        return new(events.AsSpan(start, n).ToArray());
    }

    public ValueTask<bool> CanUpdate() => new(false);
}
