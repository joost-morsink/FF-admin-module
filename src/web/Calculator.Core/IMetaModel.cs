using FfAdmin.Calculator.Core;

namespace FfAdmin.Calculator;

public interface IMetaModel
{
    Type HeaderType { get; }
    Type? KeyType { get; }
    Type DetailType { get; }
    int MaskBits(object header);
    object Empty { get; }
    object EmptyDetail { get; }
    IEventProcessor GetProcessor(IServiceProvider serviceProvider);
    IEventProcessor GetDetailProcessor(IServiceProvider serviceProvider);
    Bucket? GetBucket(object header, object key);
    /// <summary>
    /// The number that decides the bucket of a key: <c>new Bucket(KeyHash(key), maskBits)</c> is the bucket of the key
    /// under a mask of <c>maskBits</c> bits. It does not depend on the header, which lets the engine index which
    /// events touch which bucket (see EventStream.TouchIndex).
    /// </summary>
    int KeyHash(object key);
    IEnumerable<object> GetKeysForEvent(Event e);
    bool IsMegaEvent(Event e) 
        => false;
    object CleanDetail(object detail, Bucket bucket);
    
}

public interface IMetaModel<T> : IMetaModel<T, Unit, T>
    where T : class, IModel<T, Unit, T>
{
    T IMetaModel<T, Unit, T>.EmptyDetail => Empty;
    Bucket? IMetaModel<T, Unit, T>.GetBucket(T header, Unit key)
        => null;
    IEnumerable<Unit> IMetaModel<T, Unit, T>.GetKeysForEvent(Event e)
        => [Unit.Value];
    int IMetaModel<T, Unit, T>.KeyHash(Unit key)
        => 0;
    IEventProcessor<T> IMetaModel<T, Unit, T>.GetDetailProcessor(IServiceProvider serviceProvider)
        => GetProcessor(serviceProvider);
}

public interface IMetaModel<THeader, TKey, TDetail> : IMetaModel
    where THeader : class, IModel<THeader, TKey, TDetail>
    where TKey : notnull
    where TDetail : class
{
    Type IMetaModel.HeaderType => typeof(THeader);
    Type? IMetaModel.KeyType => typeof(TKey) == typeof(Unit) ? null : typeof(TKey);
    Type IMetaModel.DetailType => typeof(TDetail);
    int MaskBits(THeader header);

    int IMetaModel.MaskBits(object header)
        => MaskBits((THeader)header);

    new THeader Empty { get; }
    object IMetaModel.Empty => Empty;
    new IEventProcessor<THeader> GetProcessor(IServiceProvider serviceProvider);

    IEventProcessor IMetaModel.GetProcessor(IServiceProvider serviceProvider)
        => GetProcessor(serviceProvider);

    new TDetail EmptyDetail { get; }
    object IMetaModel.EmptyDetail => EmptyDetail;
    Bucket? GetBucket(THeader header, TKey key);

    Bucket? IMetaModel.GetBucket(object header, object key)
        => GetBucket((THeader)header, (TKey)key);

    int KeyHash(TKey key);

    int IMetaModel.KeyHash(object key)
        => KeyHash((TKey)key);

    new IEnumerable<TKey> GetKeysForEvent(Event e);

    IEnumerable<object> IMetaModel.GetKeysForEvent(Event e)
        => GetKeysForEvent(e).Cast<object>();

    new IEventProcessor<TDetail> GetDetailProcessor(IServiceProvider serviceProvider);

    IEventProcessor IMetaModel.GetDetailProcessor(IServiceProvider serviceProvider)
        => GetDetailProcessor(serviceProvider);

    TDetail CleanDetail(TDetail detail, Bucket bucket);

    object IMetaModel.CleanDetail(object detail, Bucket bucket)
        => CleanDetail((TDetail)detail, bucket);
}
