using System.Collections.Concurrent;
using System.Threading.Channels;

namespace ICR.Infra
{
    /// <summary>
    /// Avisa os navegadores conectados (SSE) que um recurso mudou ("repasses", "churches"...).
    /// O evento leva só o nome do recurso, nunca dados: a tela refaz a consulta com o próprio login.
    /// ponytail: em memória, vale para uma instância da API. Com várias instâncias, trocar por Redis pub/sub.
    /// </summary>
    public class RealtimeHub
    {
        private readonly ConcurrentDictionary<Guid, Channel<string>> _clients = new();

        public void Publish(params string[] resources)
        {
            foreach (var r in resources.Distinct())
                foreach (var ch in _clients.Values) ch.Writer.TryWrite(r);
        }

        public Subscription Subscribe()
        {
            var id = Guid.NewGuid();
            var ch = Channel.CreateBounded<string>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest });
            _clients[id] = ch;
            return new Subscription(ch.Reader, () => _clients.TryRemove(id, out _));
        }

        public sealed class Subscription : IDisposable
        {
            private readonly Action _onDispose;
            public ChannelReader<string> Reader { get; }
            public Subscription(ChannelReader<string> reader, Action onDispose) { Reader = reader; _onDispose = onDispose; }
            public void Dispose() => _onDispose();
        }
    }
}
