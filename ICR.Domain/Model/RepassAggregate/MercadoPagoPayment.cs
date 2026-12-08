using ICR.Domain.Model.ChurchAggregate;
using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace ICR.Domain.Model.RepassAggregate
{
    /// <summary>
    /// Cobrança de repasse criada no Mercado Pago. O Id é enviado como external_reference
    /// e volta no webhook, ligando o pagamento à igreja/referência.
    /// </summary>
    [Table("mercadopago_payment")]
    public class MercadoPagoPayment
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public long ChurchId { get; set; }
        [ForeignKey(nameof(ChurchId))]
        public Church? Church { get; set; }
        public long ReferenceId { get; set; }
        [ForeignKey(nameof(ReferenceId))]
        public Reference? Reference { get; set; }
        public decimal Amount { get; set; }
        public string? PreferenceId { get; set; }
        // Orders API (calculadora): id da order e cálculo pendente (JSON) até o pagamento ser confirmado
        public string? OrderId { get; set; }
        public string? Payload { get; set; }
        public string? CheckoutUrl { get; set; }
        public long? MercadoPagoPaymentId { get; set; }
        public string Status { get; set; } = "pending";
        // Preenchido uma única vez: garante que o repasse é registrado só uma vez por cobrança
        public DateTime? RegisteredAt { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
