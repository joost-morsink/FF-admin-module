using System.Buffers;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace FfAdmin.Calculator;

public record HistoryHash : IModel<HistoryHash>
{
    public static IMetaModel<HistoryHash> GetMetaModel()
        => Meta.Instance;
    static IMetaModel IModel.GetMetaModel()
        => GetMetaModel();
    
    private class Meta : IModel<HistoryHash>.BaseSimpleMetaModel
    {
        public static Meta Instance { get; } = new();
        public override HistoryHash Empty => new();
        public override IEventProcessor<HistoryHash> GetProcessor(IServiceProvider serviceProvider)
            => new Impl();
    }
    public static implicit operator HistoryHash(string str)
        => new(Convert.FromBase64String(str));
    public static implicit operator HistoryHash(Span<byte> bytes)
        => new(bytes.ToArray());
    public HistoryHash() : this(new byte[32])
    {
        
    }
    public HistoryHash(byte[] hash)
    {
        if(hash is null)
            throw new ArgumentNullException(nameof(hash));
        if(hash.Length!=32)
            throw new ArgumentException("Hash must be 32 bytes long", nameof(hash));
        Hash = hash;
    }
    public byte[] Hash { get; }
    public static HistoryHash Empty { get; } = new();
    public static IEventProcessor<HistoryHash> GetProcessor(IServiceProvider services)
        => new Impl();

    private class Impl : EventProcessor<HistoryHash>
    {
        protected override BaseCalculation GetCalculation(IContext previousContext, IContext currentContext)
        {
            return new Calc(previousContext, currentContext);
        }

        private sealed class Calc(IContext previousContext, IContext currentContext) : BaseCalculation(previousContext, currentContext)
        {
            protected override async ValueTask<HistoryHash> Default(HistoryHash model, Event e)
            {
                // SHA256.HashData is stateless and thread safe (a shared SHA256 instance is not).
                var json = e.ToJsonString();
                var buffer = ArrayPool<byte>.Shared.Rent(model.Hash.Length + Encoding.UTF8.GetMaxByteCount(json.Length));
                try
                {
                    model.Hash.CopyTo(buffer, 0);
                    var length = model.Hash.Length + Encoding.UTF8.GetBytes(json, 0, json.Length, buffer, model.Hash.Length);
                    return new(SHA256.HashData(buffer.AsSpan(0, length)));
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }
    }
}
