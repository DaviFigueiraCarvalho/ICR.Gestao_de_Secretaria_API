namespace ICR.Application.DTOs
{
    /// <summary>Igreja, referência e valores do mês: tudo o que a calculadora precisa.</summary>
    public class CalculadoraValoresDTO
    {
        public long ChurchId { get; set; }
        public long Reference { get; set; }
        public decimal Arrecadacao { get; set; }
        public decimal Aluguel { get; set; }
        public decimal Luz { get; set; }
        public decimal Agua { get; set; }
        public decimal MaterialLimpeza { get; set; }
        public decimal Iptu { get; set; }
        public decimal Internet { get; set; }
        public decimal Contador { get; set; }
        public decimal Alarme { get; set; }
    }

    public class CalculadoraRepasseDTO : CalculadoraValoresDTO
    {
        /// <summary>Valor líquido digitado à mão (sem usar a calculadora). A taxa do Mercado Pago é somada na cobrança.</summary>
        public decimal? ValorManual { get; set; }

        /// <summary>"pix" ou "card" (cartão de crédito à vista).</summary>
        public string Method { get; set; } = "pix";
        public string PayerEmail { get; set; } = string.Empty;
        /// <summary>Cartão: token gerado pelo MercadoPago.js no front.</summary>
        public string? CardToken { get; set; }
        /// <summary>Cartão: bandeira (visa, master, elo...).</summary>
        public string? PaymentMethodId { get; set; }
        /// <summary>Device ID gerado pelo MercadoPago.js (MP_DEVICE_SESSION_ID); vai no header X-meli-session-id.</summary>
        public string? DeviceId { get; set; }
    }

    /// <summary>Referência ainda não repassada por uma igreja.</summary>
    public class ReferenciaPendenteDTO
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public DateTime CompetenceDate { get; set; }
    }

    public class CalculadoraLinkResponseDTO
    {
        /// <summary>Token assinado: vai na URL de pagamento. Quem tem o token paga sem login.</summary>
        public string Token { get; set; } = string.Empty;
        public DateTime ExpiresAt { get; set; }
        public decimal Reserva { get; set; }
        public decimal ValorRepasse { get; set; }
    }

    public class CalculadoraLinkInfoDTO : CalculadoraValoresDTO
    {
        public string ChurchName { get; set; } = string.Empty;
        public string ReferenceName { get; set; } = string.Empty;
        public decimal Reserva { get; set; }
        public decimal ValorRepasse { get; set; }
        public DateTime ExpiresAt { get; set; }
        /// <summary>true se a igreja já repassou essa referência (link já usado).</summary>
        public bool Paid { get; set; }
    }

    public class CalculadoraLinkPagarDTO
    {
        public string Method { get; set; } = "pix";
        public string PayerEmail { get; set; } = string.Empty;
        public string? CardToken { get; set; }
        public string? PaymentMethodId { get; set; }
        public string? DeviceId { get; set; }
    }

    /// <summary>Cálculo pré-preenchido guardado no cache do servidor até o pagamento ser confirmado.</summary>
    public class CalculadoraRascunhoDTO
    {
        public Guid Id { get; set; }
        public long ChurchId { get; set; }
        public long Reference { get; set; }
        public string ChurchName { get; set; } = string.Empty;
        public string ReferenceName { get; set; } = string.Empty;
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
        public decimal ValorRepasse { get; set; }
        /// <summary>true quando o valor foi digitado à mão (sem calculadora).</summary>
        public bool Manual { get; set; }
        public DateTime ExpiresAt { get; set; }
    }

    public class CalculadoraLinkStatusDTO
    {
        public bool Paid { get; set; }
        public long? RepassId { get; set; }
    }

    public class CalculadoraRepasseResponseDTO
    {
        public Guid PaymentId { get; set; }
        public decimal Reserva { get; set; }
        public decimal ValorRepasse { get; set; }
        public decimal ValorCobrado { get; set; }
        public string MercadoPagoOrderId { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        /// <summary>Preenchido só se o pagamento já foi confirmado (cartão); no Pix vem depois, pelo webhook.</summary>
        public long? RepassId { get; set; }
        public string? PixQrCode { get; set; }
        public string? PixQrCodeBase64 { get; set; }
        public string? TicketUrl { get; set; }
    }
}
