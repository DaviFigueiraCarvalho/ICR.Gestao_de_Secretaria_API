using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace ICR.Domain.Model.RepassAggregate
{
    /// <summary>
    /// Registro de um cálculo da Calculadora de Repasse. Só existe depois do pagamento confirmado. Igreja e referência vêm do Repass.
    /// </summary>
    [Table("calculadora")]
    public class Calculadora
    {
        public long Id { get; set; }
        public long RepassId { get; set; }
        [ForeignKey(nameof(RepassId))]
        public Repass? Repass { get; set; }

        public decimal Arrecadacao { get; set; }
        public decimal Aluguel { get; set; }
        public decimal Luz { get; set; }
        public decimal Agua { get; set; }
        public decimal MaterialLimpeza { get; set; }
        public decimal Iptu { get; set; }
        public decimal Internet { get; set; }
        public decimal Contador { get; set; }
        public decimal Alarme { get; set; }
        public decimal Reserva { get; set; }

        /// <summary>Valor que a igreja deve receber (resultado da calculadora).</summary>
        public decimal ValorRepasse { get; set; }
        /// <summary>Valor cobrado do pagador (repasse + taxa do Mercado Pago).</summary>
        public decimal ValorCobrado { get; set; }
        public string MetodoPagamento { get; set; } = "pix";
        public string? MercadoPagoOrderId { get; set; }
        public string? MercadoPagoStatus { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
