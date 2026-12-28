using ICR.Application.DTOs;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace ICR.Infra
{
    public record PendingAccessRequest(long Id, long? MemberId, string Phone, NewFamilyRequestDTO? NewFamily, DateTime CreatedAt);

    /// <summary>
    /// Pedidos de cadastro aguardando aprovação. Ficam só em memória, nunca no banco.
    /// ponytail: somem quando a API reinicia e não são divididos entre réplicas; Redis se isso incomodar.
    /// </summary>
    public class AccessRequestStore
    {
        // teto contra enxurrada anônima
        private const int Maximum = 500;

        private readonly ConcurrentDictionary<long, PendingAccessRequest> _pending = new();
        // começa no relógio para um id antigo, de antes de reiniciar, não apontar para outro pedido
        private long _lastId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public IReadOnlyList<PendingAccessRequest> All() => _pending.Values.OrderBy(r => r.Id).ToList();

        public PendingAccessRequest? Find(long id) => _pending.GetValueOrDefault(id);

        /// <summary>Repetir o envio (mesma pessoa, mesmo número) não duplica o pedido.</summary>
        public void Add(long? memberId, string phone, NewFamilyRequestDTO? newFamily)
        {
            lock (_pending)
            {
                if (_pending.Values.Any(r => r.MemberId == memberId && r.Phone == phone)) return;
                if (_pending.Count >= Maximum)
                    throw new BusinessRuleException("Há muitos pedidos na fila. Fale com a secretaria.");

                var id = Interlocked.Increment(ref _lastId);
                _pending[id] = new PendingAccessRequest(id, memberId, phone, newFamily, DateTime.UtcNow);
            }
        }

        public bool Remove(long id) => _pending.TryRemove(id, out _);

        public void RemoveMember(long memberId)
        {
            foreach (var request in _pending.Values.Where(r => r.MemberId == memberId))
                Remove(request.Id);
        }
    }
}
