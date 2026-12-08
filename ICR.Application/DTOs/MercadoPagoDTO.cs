namespace ICR.Application.DTOs
{
    public class MercadoPagoCheckoutDTO
    {
        public long ChurchId { get; set; }
        public long Reference { get; set; }
        public decimal Amount { get; set; }
    }

    public class MercadoPagoCheckoutResponseDTO
    {
        public Guid PaymentId { get; set; }
        public string CheckoutUrl { get; set; } = string.Empty;
    }
}
