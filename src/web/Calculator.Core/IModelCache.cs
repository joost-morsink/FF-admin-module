namespace FfAdmin.Calculator.Core;

public interface IModelCache
{
    Task<int[]> GetIndexes();
    Task<int[]> GetStoredIndexes();
    Task<int?> GetIndexLowerThanOrEqual(int index);
    Task<int?> GetIndexGreaterThanOrEqual(int index);
    Task<(Type, object)[]> GetAvailableData(IEnumerable<Type> types, int index);
    Task<object?> Get(int index, IMetaModel type);
    Task<object?> Get(int index, IMetaModel model, Bucket bucket);
    async Task<T?> Get<T>(int index) 
        where T : class, IModel
        => (T?) await Get(index, T.GetMetaModel());
    async Task<T?> Get<T>(int index, Bucket bucket)
        where T : class, IModel
        => (T?) await Get(index, T.GetMetaModel(), bucket);
    Task Put(int index, IMetaModel metamodel, object model);
    Task Put(int index, IMetaModel metamodel, Bucket bucket, object model);
    Task Put<T>(int index, T model) 
        where T : class, IModel
        => Put(index, T.GetMetaModel(), model);

    Task Put<T,K,D>(int index, Bucket bucket, T model)
        where T : class, IModel<T,K,D>
        where K : notnull
        where D : class
        => Put(index, T.GetMetaModel(), model);
    
    /// <summary>
    /// Forgets all stored positions except the given ones. The stored positions are the retention ladder of the
    /// cache strategy; without pruning every new event adds positions and none ever go away, and the history
    /// index grows without bound. Views on part of the history (prefix, theory) must not prune.
    /// </summary>
    Task Prune(IReadOnlySet<int> keep) => Task.CompletedTask;

    IModelCache GetPrefix(int count) => Prefixed.From(this, count);

    /// <summary>
    /// A view of this cache that only knows positions up to and including the last position the stream shares with
    /// the stored history. A stream with hypothetical events (a theory) must not read or write anything beyond it:
    /// the stored hash index belongs to the real history.
    /// </summary>
    IModelCache LimitedTo(Func<ValueTask<int>> lastSharedPosition) => new Limited(this, lastSharedPosition);

    public static IModelCache Empty { get; } = new EmptyImpl();
    private class EmptyImpl : IModelCache
    {
        public Task<int[]> GetIndexes()
            => Task.FromResult(Array.Empty<int>());
        
        public Task<int[]> GetStoredIndexes()
            => Task.FromResult(Array.Empty<int>());
        
        public Task<int?> GetIndexLowerThanOrEqual(int index)
            => Task.FromResult(default(int?));

        public Task<int?> GetIndexGreaterThanOrEqual(int index)
            => Task.FromResult(default(int?));

        public Task<(Type, object)[]> GetAvailableData(IEnumerable<Type> types, int index)
            => Task.FromResult(Array.Empty<(Type, object)>());

        public Task<object?> Get(int index, IMetaModel model)
            => Task.FromResult<object?>(null);
        public Task<object?> Get(int index, IMetaModel model, Bucket bucket)
            => Task.FromResult<object?>(null);
        
        public Task Put(int index, IMetaModel type, object model)
            => Task.CompletedTask;
        public Task Put(int index, IMetaModel type, Bucket bucket, object model)
            => Task.CompletedTask;
    }

    private class Prefixed : IModelCache
    {
        public static Prefixed From(IModelCache cache, int count)
        {
            if (cache is Prefixed p && p._count >= count)
                return new(p._inner, count);
            return new(cache, count);
        }
        private readonly IModelCache _inner;
        private readonly int _count;

        public Prefixed(IModelCache inner, int count)
        {
            _inner = inner;
            _count = count;
        }

        public async Task<int[]> GetIndexes()
            => (await _inner.GetIndexes()).TakeWhile(x => x < _count).ToArray();

        public Task<int[]> GetStoredIndexes()
            => _inner.GetStoredIndexes();
        
        public Task<int?> GetIndexLowerThanOrEqual(int index)
            => _inner.GetIndexLowerThanOrEqual(Math.Min(index, _count - 1));

        public Task<int?> GetIndexGreaterThanOrEqual(int index)
            => _inner.GetIndexGreaterThanOrEqual(Math.Min(index, _count - 1));

        public Task<(Type, object)[]> GetAvailableData(IEnumerable<Type> types, int index)
            => _inner.GetAvailableData(types, index);

        public async Task<object?> Get(int index, IMetaModel type)
            => index >= _count ? null : await _inner.Get(index, type);
        public async Task<object?> Get(int index, IMetaModel type, Bucket bucket)
            => index >= _count ? null : await _inner.Get(index, type, bucket);

        public async Task Put(int index, IMetaModel type, object model)
        {
            if (index <= _count)
                await _inner.Put(index, type, model);
        }
        public async Task Put(int index, IMetaModel type, Bucket bucket, object model)
        {
            if (index <= _count)
                await _inner.Put(index, type, bucket, model);
        }
    }

    private class Limited(IModelCache inner, Func<ValueTask<int>> lastSharedPosition) : IModelCache
    {
        public async Task<int[]> GetIndexes()
        {
            var limit = await lastSharedPosition();
            return (await inner.GetIndexes()).Where(x => x <= limit).ToArray();
        }

        public Task<int[]> GetStoredIndexes()
            => inner.GetStoredIndexes();

        public async Task<int?> GetIndexLowerThanOrEqual(int index)
            => await inner.GetIndexLowerThanOrEqual(Math.Min(index, await lastSharedPosition()));

        public async Task<int?> GetIndexGreaterThanOrEqual(int index)
        {
            var limit = await lastSharedPosition();
            var found = await inner.GetIndexGreaterThanOrEqual(index);
            return found <= limit ? found : null;
        }

        public async Task<(Type, object)[]> GetAvailableData(IEnumerable<Type> types, int index)
            => index > await lastSharedPosition() ? [] : await inner.GetAvailableData(types, index);

        public async Task<object?> Get(int index, IMetaModel type)
            => index > await lastSharedPosition() ? null : await inner.Get(index, type);

        public async Task<object?> Get(int index, IMetaModel type, Bucket bucket)
            => index > await lastSharedPosition() ? null : await inner.Get(index, type, bucket);

        public async Task Put(int index, IMetaModel type, object model)
        {
            if (index <= await lastSharedPosition())
                await inner.Put(index, type, model);
        }

        public async Task Put(int index, IMetaModel type, Bucket bucket, object model)
        {
            if (index <= await lastSharedPosition())
                await inner.Put(index, type, bucket, model);
        }
    }
}
