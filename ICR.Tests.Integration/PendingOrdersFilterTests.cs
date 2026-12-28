using ICR.API;
using ICR.Domain.Model.RepassAggregate;
using Xunit;

namespace ICR.Tests.Integration
{
    public class PendingOrdersFilterTests
    {
        [Theory]
        [InlineData("processed", true)]   // registro falhou no meio: tenta de novo
        [InlineData("action_required", true)]
        [InlineData("status_novo_do_mp", true)]
        [InlineData("canceled", false)]
        [InlineData("expired", false)]
        public void Consulta_orders_antigas_nao_registradas(string status, bool esperado)
        {
            var p = new MercadoPagoPayment { OrderId = "ORD1", Status = status, CreatedAt = DateTime.UtcNow.AddDays(-30) };
            Assert.Equal(esperado, PendingOrdersWorker.Pendentes.Compile()(p));
        }
    }
}
