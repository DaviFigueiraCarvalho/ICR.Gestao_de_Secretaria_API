using ICR.Domain.Model.RepassAggregate;
using ICR.Infra;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace ICR.API
{
    /// <summary>
    /// A cada 30s consulta no Mercado Pago todas as orders ainda não registradas e registra as aprovadas,
    /// sem depender do webhook nem de alguém com a tela aberta.
    /// </summary>
    public class PendingOrdersWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IConfiguration _config;
        private readonly ILogger<PendingOrdersWorker> _logger;

        // Sem limite de idade e sem lista de status "pendentes": só sai da consulta quem registrou ou morreu no MP.
        // "processed" sem RegisteredAt = o registro falhou no meio e precisa ser refeito.
        public static readonly Expression<Func<MercadoPagoPayment, bool>> Pendentes = p =>
            p.OrderId != null && p.RegisteredAt == null
            && p.Status != "canceled" && p.Status != "expired" && p.Status != "failed" && p.Status != "refunded";

        public PendingOrdersWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<PendingOrdersWorker> logger)
        {
            _scopes = scopes;
            _config = config;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            do
            {
                if (string.IsNullOrWhiteSpace(_config["MP_ACCESS_TOKEN"])) continue;
                try { await RunOnceAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Falha ao consultar as orders pendentes");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }

        private async Task RunOnceAsync(CancellationToken ct)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ConnectionContext>();
            var orders = await db.MercadoPagoPayments.AsNoTracking()
                .Where(Pendentes)
                .Select(p => p.OrderId!).ToListAsync(ct);

            foreach (var orderId in orders)
            {
                // um escopo por order: o DbContext não fica com estado de uma para a outra
                using var s = _scopes.CreateScope();
                try { await s.ServiceProvider.GetRequiredService<CalculadoraService>().HandleOrderNotificationAsync(orderId); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Falha ao consultar a order {Id}", orderId);
                }
            }
        }
    }
}
