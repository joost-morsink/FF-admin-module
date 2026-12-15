using System.Text.Json.Serialization;

namespace FfAdmin.Calculator;

[JsonConverter(typeof(FractionSetJsonConverter))]
public class FractionSet : IReadOnlyDictionary<string, Real>
{
    internal ImmutableDictionary<string, Real> Fractions { get; }
    internal Real Divisor { get; }

    private FractionSet(ImmutableDictionary<string, Real> fractions, Real divisor)
    {
        Fractions = fractions;
        Divisor = divisor;
    }

    public static FractionSet Empty { get; } = new(ImmutableDictionary<string, Real>.Empty, (Real)0);

    public FractionSet Add(string key, Real fraction)
    {
        var negate = Fractions.TryGetValue(key, out var old) ? old : 0;
        var added = Divisor == 0 ? 1 : fraction * Divisor;
        var newFractions = Fractions.Add(key, added);
        var newDivisor = Divisor + added - negate;
        return new(newFractions, newDivisor);
    }

    public FractionSet AddRange(IEnumerable<(string, Real)> entries)
    {
        var e = entries.ToArray();
        if (Divisor == 0)
        {
            var newFractions = e.Aggregate(Fractions,
                (acc, f) => acc.Add(f.Item1, f.Item2));
            var newDivisor = e.Sum(f => f.Item2);
            return new(newFractions, newDivisor);
        }
        else
        {
            // Todo: compensate for existing entries
            var newFractions = e.Aggregate(Fractions,
                (acc, f) => acc.Add(f.Item1, Divisor * f.Item2));
            var newDivisor = Divisor * (1 + e.Sum(f => f.Item2));
            return new(newFractions, newDivisor);
        }
    }


    public FractionSet Remove(string key)
    {
        var negate = Fractions.TryGetValue(key, out var old) ? old : 0;
        var newFractions = Fractions.Remove(key);
        var newDivisor = Divisor - negate;
        return new(newFractions, newDivisor);
    }

    public FractionSet RemoveRange(IEnumerable<string> keys)
        => keys.Aggregate(this, (acc, k) => acc.Remove(k));

    public bool ContainsKey(string key)
        => Fractions.ContainsKey(key);

    public bool TryGetValue(string key, out Real value)
    {
        if (Fractions.TryGetValue(key, out var val))
        {
            value = val / Divisor;
            return true;
        }

        value = 0m;
        return false;
    }

    public Real this[string key] => Fractions.TryGetValue(key, out var frac) ? frac / Divisor : 0;
    public IEnumerable<string> Keys => Fractions.Keys;
    public IEnumerable<Real> Values => Fractions.Values.Select(x => x / Divisor);

    public IEnumerator<KeyValuePair<string, Real>> GetEnumerator()
    {
        // Ordinal key order: anything that accumulates over the fractions must not depend on the per-process string hash seed
        foreach (var (key, value) in Fractions.OrderBy(f => f.Key, StringComparer.Ordinal))
            yield return new KeyValuePair<string, Real>(key, value / Divisor);
    }

    IEnumerator IEnumerable.GetEnumerator()
        => GetEnumerator();

    public int Count => Fractions.Count;

    public FractionSet Aggregate(Func<string, string> group)
    {
        var q = Fractions.OrderBy(f => f.Key, StringComparer.Ordinal).GroupBy(f => group(f.Key), f => f.Value)
            .ToImmutableDictionary(g => g.Key, g => g.Sum());
        return new(q, Divisor);
    }

    public ImmutableDictionary<string, FractionSet> Group(Func<string, string> group)
    {
        var q = Fractions.OrderBy(f => f.Key, StringComparer.Ordinal).GroupBy(f => group(f.Key))
            .Select(g => (g.Key, Dictionary: g
                .ToImmutableDictionary(
                    f => f.Key,
                    f => f.Value)))
            .ToImmutableDictionary(
                d => d.Key,
                d => new FractionSet(d.Dictionary, SumOrdered(d.Dictionary)));
        return q;
    }
    /// <summary>The sum of the values in ordinal key order, so that it does not depend on the hash order of the dictionary.</summary>
    internal static Real SumOrdered(IEnumerable<KeyValuePair<string, Real>> values)
        => values.OrderBy(v => v.Key, StringComparer.Ordinal).Sum(v => v.Value);

    public FractionSet Filter(Func<string, bool> filter)
    {
        var q = Fractions.Where(f => filter(f.Key)).ToImmutableDictionary();
        return new(q, SumOrdered(q));
    }
    
    public FractionSet Normalize()
    {
        var sum = SumOrdered(Fractions);
        return Fractions.ToImmutableDictionary(x => x.Key, x => x.Value / sum);
    }

    public static implicit operator FractionSet(ImmutableDictionary<string, Real> dict)
    {
        var sum = SumOrdered(dict);
        return new(dict, sum);
    }

    public SerializationData ToSerializationData()
        => SerializationData.FromFractionSet(this);
    
    public record SerializationData
    {
        [JsonConstructor]
        private SerializationData(Real Divisor, ImmutableDictionary<string, Real> Data)
        {
            this.Divisor = Divisor;
            this.Data = Data;
        }
        public Real Divisor { get; }
        public ImmutableDictionary<string, Real> Data { get; }
        
        public FractionSet ToFractionSet()
            => new(Data, Divisor);
        public static SerializationData FromFractionSet(FractionSet fs)
            => new(fs.Divisor, fs.Fractions);
    }
}
