using System.Collections.Concurrent;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using InvalidOperationException = System.InvalidOperationException;

namespace FfAdmin.Calculator.Core;

public partial class EventStream
{
    public static EventStream Empty(IServiceProvider serviceProvider, IModelCacheStrategy modelCacheStrategy)
        => new(serviceProvider, serviceProvider.GetRequiredService<MetaModels>(), IEventRepository.Empty, IModelCache.Empty, modelCacheStrategy);

    public EventStream(IServiceProvider serviceProvider, MetaModels metaModels,
        IEventRepository events, IModelCache modelCache, IModelCacheStrategy modelCacheStrategy)
    { 
        _serviceProvider = serviceProvider;
        _metaModels = metaModels;
        _modelCache = modelCache;
        _modelCacheStrategy = modelCacheStrategy;
        Events = events;
        _contexts = new();
    }

    public IEventRepository Events { get; }
    private readonly IServiceProvider _serviceProvider;
    private readonly MetaModels _metaModels;
    private readonly IModelCache _modelCache;
    private readonly IModelCacheStrategy _modelCacheStrategy;
    private readonly ConcurrentDictionary<int, IContext> _contexts;

    // One context per position: the contexts of a stream share their memo, so a second instance for the same position
    // would calculate everything again.
    private async ValueTask<IContext> GetContextAtPosition(int index)
        => _contexts.TryGetValue(index, out var context)
            ? context
            : _contexts.GetOrAdd(index, await CreateContextForPosition(index));

    /// <summary>
    /// A stream with hypothetical events after the current ones. It shares the cache with this stream for the
    /// positions both have in common, and never reads or writes beyond them.
    /// </summary>
    public EventStream AddEvents(IEnumerable<Event> events)
    {
        var shared = Events;
        return new(_serviceProvider, _metaModels, Events.AddEvents(events),
            _modelCache.LimitedTo(() => shared.Count()), _modelCacheStrategy) {OnWriteError = OnWriteError};
    }

    public EventStream Prefix(int count)
        => new(_serviceProvider, _metaModels, Events.Prefixed(count), _modelCache.GetPrefix(count + 1), _modelCacheStrategy)
            {OnWriteError = OnWriteError};

    private async Task<IContext> CreateContextForPosition(int position)
    {
        if (position <= 0)
            return new ZeroContext(_metaModels);

        var e = await Events.GetEvent(position - 1);
        if (e is null)
            return await GetAtPosition(await Events.Count());
        
        var res = new ContextImpl(this, () => GetContextAtPosition(position - 1), e, position);
        if ((await _calculationPositions.Positions).Contains(position))
            return new CachedContext(res, () => GetContextAtPosition(position - 1), this, e, position); 
        
        return res;
    }

    private async Task LoadContexts(int from, int to)
    {
        for (int i = from; i <= to; i++)
        {
            if (!_contexts.ContainsKey(i))
            {
                _contexts.TryAdd(i, await CreateContextForPosition(i));
            }
        }
    }

    public async Task<IContext> GetAtPosition(int index)
    {
        _calculationPositions = new(_modelCache.GetIndexes(), Events.StoredCount());
        var lowerbound = await _modelCache.GetIndexLowerThanOrEqual(index) ?? 0;
        await LoadContexts(lowerbound, index);
        return _contexts[index];
    }

    private record struct CalculationValues(Task<int[]> Positions, ValueTask<int> Count);

    private CalculationValues _calculationPositions;
    // Calculated models wait here until Flush writes the worthwhile ones to the cache. The queue belongs to this
    // stream: what a stream calculated is only ever written to the cache of that stream.
    private readonly ConcurrentQueue<(int, IMetaModel, Bucket?, object)> _pendingWrites = new();
    private readonly SemaphoreSlim _flushLock = new(1);

    /// <summary>Called when writing to the cache fails. A failing cache write must never fail the request.</summary>
    public Action<Exception>? OnWriteError { get; set; }

    // What has been queued once is not queued again: a bucket can be handed to a cache position by several lookups.
    private readonly ConcurrentDictionary<(int, Type, Bucket?), byte> _queued = new();

    private void OnCalculated(int index, IMetaModel metamodel, Bucket? bucket, object model)
    {
        if (_queued.TryAdd((index, metamodel.HeaderType, bucket), 0))
            _pendingWrites.Enqueue((index, metamodel, bucket, model));
    }

    /// <summary>
    /// Writes the models this stream calculated to the cache, for the positions the cache strategy wants. The
    /// positions are decided once per flush. Safe to call repeatedly and concurrently; it returns when everything
    /// calculated so far has been written.
    /// </summary>
    public async Task Flush()
    {
        if (_pendingWrites.IsEmpty)
            return;
        await _flushLock.WaitAsync();
        try
        {
            if (_pendingWrites.IsEmpty)
                return;
            var count = await Events.StoredCount();
            var positions = _modelCacheStrategy.Optimize(await _modelCache.GetStoredIndexes(), count);
            var wrote = false;

            while (_pendingWrites.TryDequeue(out var item))
            {
                var (index, metaModel, bucket, model) = item;
                if (!_modelCacheStrategy.ShouldCache(positions, count, index))
                    continue;
                try
                {
                    if (bucket is null)
                        await _modelCache.Put(index, metaModel, model);
                    else
                        await _modelCache.Put(index, metaModel, bucket.Value, metaModel.CleanDetail(model, bucket.Value));
                    wrote = true;
                }
                catch (Exception ex)
                {
                    OnWriteError?.Invoke(ex);
                }
            }

            if (wrote)
                await PruneStoredPositions(count);
        }
        finally
        {
            _flushLock.Release();
        }
    }

    private Task<int[]>? _writePositions;

    /// <summary>The positions this stream will write to the cache (the ones <see cref="Flush"/> accepts), decided once.</summary>
    private Task<int[]> WritePositions()
        => _writePositions ??= Task.Run(async () =>
            _modelCacheStrategy.Optimize(await _modelCache.GetStoredIndexes(), await Events.StoredCount()));

    private async Task PruneStoredPositions(int count)
    {
        try
        {
            var ladder = _modelCacheStrategy.Optimize(await _modelCache.GetStoredIndexes(), count);
            await _modelCache.Prune(ladder.ToHashSet());
        }
        catch (Exception ex)
        {
            OnWriteError?.Invoke(ex);
        }
    }

    public async Task<T> Get<T>(int index)
        where T : class
    {
        _calculationPositions = new(_modelCache.GetIndexes(), Events.StoredCount());

        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Index must be non-negative");
        int cont = index;
        while (true)
        {
            try
            {
                var context = await GetAtPosition(index);
                return (T?)await context.GetContext(typeof(T)) ?? throw new InvalidOperationException($"Eventprocessor for {typeof(T)} not found");
            }
            catch (MissingDataException mde)
            {
                if (mde.Index >= cont)
                    throw;
                var newLowerBound = await _modelCache.GetIndexLowerThanOrEqual(mde.Index - 1);
                cont = newLowerBound ?? 0;
                await LoadContexts(await _modelCache.GetIndexLowerThanOrEqual(mde.Index - 1) ?? 0, mde.Index);
            }
        }
    }
    public async Task<D> Get<T,K,D>(int index, K key)
        where T : class, IModel<T,K,D>
        where K : notnull
        where D : class
    {
        _calculationPositions = new(_modelCache.GetIndexes(), Events.StoredCount());

        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Index must be non-negative");
        int cont = index;
        while (true)
        {
            try
            {
                var context = await GetAtPosition(index);
                var header = (T?)await context.GetContext(typeof(T)) ?? throw new InvalidOperationException($"Eventprocessor for {typeof(T)} not found");
                var detail = await context.GetContext(header, key);
                
                return (D?)detail ?? throw new InvalidOperationException($"Eventprocessor for {typeof(D)} not found");
            }
            catch (MissingDataException mde)
            {
                if (mde.Index >= cont)
                    throw;
                var newLowerBound = await _modelCache.GetIndexLowerThanOrEqual(mde.Index - 1);
                cont = newLowerBound ?? 0;
                await LoadContexts(await _modelCache.GetIndexLowerThanOrEqual(mde.Index - 1) ?? 0, mde.Index);
            }
        }
    }

    public async Task<IContext> GetLast() => await GetAtPosition(await Events.Count());

}
