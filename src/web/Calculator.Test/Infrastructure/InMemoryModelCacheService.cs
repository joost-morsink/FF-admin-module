using System.Collections.Concurrent;
using FfAdmin.ModelCache.Abstractions;

namespace FfAdmin.Calculator.Test.Infrastructure;

/// <summary>
/// An in-memory <see cref="IModelCacheService"/> (the blob storage layer). All methods complete synchronously,
/// so the fire-and-forget write queue of <see cref="EventStream"/> drains inline. It counts what a real store would
/// see: reads, misses and writes.
/// </summary>
public sealed class InMemoryModelCacheService : IModelCacheService
{
    private readonly ConcurrentDictionary<string, HashesForBranch> _hashes = new();
    private readonly ConcurrentDictionary<(string Hash, string Type), byte[]> _data = new();
    private int _reads, _misses, _writes;

    public int Reads => _reads;
    public int Misses => _misses;
    public int Writes => _writes;
    public int DataCount => _data.Count;

    public void ResetCounters()
    {
        _reads = 0;
        _misses = 0;
        _writes = 0;
    }

    public Task<string[]> GetBranches() => Task.FromResult(_hashes.Keys.ToArray());

    public Task ClearCache()
    {
        _hashes.Clear();
        _data.Clear();
        return Task.CompletedTask;
    }

    public Task RemoveBranch(string branchName)
    {
        _hashes.TryRemove(branchName, out _);
        return Task.CompletedTask;
    }

    public Task RemoveModel(string type)
    {
        foreach (var key in _data.Keys.Where(k => k.Type == type || k.Type.StartsWith(type + "_")).ToArray())
            _data.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task<HashesForBranch> GetHashesForBranch(string branchName)
        => Task.FromResult(_hashes.GetValueOrDefault(branchName) ?? HashesForBranch.Empty);

    public Task PutHashesForBranch(string branchName, HashesForBranch data)
    {
        Interlocked.Increment(ref _writes);
        _hashes[branchName] = data;
        return Task.CompletedTask;
    }

    public Task<string[]> GetTypesForHash(HashValue hash)
    {
        var key = Key(hash);
        return Task.FromResult(_data.Keys.Where(k => k.Hash == key).Select(k => k.Type).ToArray());
    }

    public Task<byte[]?> GetData(HashValue hash, string type)
    {
        Interlocked.Increment(ref _reads);
        if (_data.TryGetValue((Key(hash), type), out var bytes))
            return Task.FromResult<byte[]?>(bytes);
        Interlocked.Increment(ref _misses);
        return Task.FromResult<byte[]?>(null);
    }

    public Task PutData(HashValue hash, string type, byte[] data)
    {
        Interlocked.Increment(ref _writes);
        _data[(Key(hash), type)] = data;
        return Task.CompletedTask;
    }

    public Task<bool> RunGarbageCollection() => Task.FromResult(false);

    private static string Key(HashValue hash) => Convert.ToHexString(hash.AsSpan());
}
