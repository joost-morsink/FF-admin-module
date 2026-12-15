
namespace FfAdmin.Calculator.Core;
public partial class EventStream
{
    private class CachedContext : IContext
    {
        private readonly IContext _inner;
        private readonly Lazy<ValueTask<IContext>> _previous;
        private readonly EventStream _parent;
        private readonly int _index;
        private TypedDictionary _values = TypedDictionary.Empty;
        private TypedBucketDictionary _bucketValues = TypedBucketDictionary.Empty;

        public CachedContext(IContext inner, Func<ValueTask<IContext>> previous, EventStream parent, Event @event, int index)
        {
            _inner = inner;
            _previous = new Lazy<ValueTask<IContext>>(previous);
            _parent = parent;
            Event = @event;
            _index = index;
        }

        private readonly object _gate = new();

        /// <summary>The context that calculates what the cache does not have.</summary>
        internal ICalculatingContext Inner => (ICalculatingContext) _inner;

        /// <summary>The model from the cache, or null. Hits are remembered.</summary>
        internal async ValueTask<object?> TryGetCached(Type type)
        {
            lock (_gate)
                if (_values.Values.TryGetValue(type, out var known))
                    return known;
            var model = await _parent._modelCache.Get(_index, _parent._metaModels.Get(type)!);
            if (model is null)
                return null;
            lock (_gate)
                _values = _values.Set(type, model);
            return model;
        }

        internal async ValueTask<object?> TryGetCached(object header, object key)
        {
            var type = header.GetType();
            var metaModel = _parent._metaModels.Get(type);
            if (metaModel is null)
                throw new ArgumentException($"Cannot find metamodel for model type {type}.");
            var bucket = metaModel.GetBucket(header, key);
            if (bucket is null)
                throw new ArgumentException($"Cannot find bucket for model type {type} with key {key}.");
            lock (_gate)
                if (_bucketValues.Contains(type, bucket.Value))
                    return _bucketValues.Get(type, bucket.Value);
            var model = await _parent._modelCache.Get(_index, metaModel, bucket.Value);
            if (model is null)
                return null;
            lock (_gate)
                _bucketValues = _bucketValues.Set(type, bucket.Value, model);
            return model;
        }

        public async ValueTask<object?> GetContext(Type type)
            => await TryGetCached(type) ?? await _inner.GetContext(type);

        public async ValueTask<object?> GetContext(object header, object key)
            => await TryGetCached(header, key) ?? await _inner.GetContext(header, key);

        public IEnumerable<Type> AvailableContexts => _parent._metaModels.AvailableTypes;
        public ValueTask<IContext> Previous => _previous.Value;
        public Event Event { get; }
    }
}
