using ICR.Application.DTOs;
using ICR.Infra;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Text.Json;

namespace ICR.API.Controllers
{
    [ApiController]
    [Route("api/mercadopago")]
    public class MercadoPagoController : ControllerBase
    {
        private readonly MercadoPagoService _service;
        private readonly CalculadoraService _calculadora;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<MercadoPagoController> _logger;

        public MercadoPagoController(MercadoPagoService service, CalculadoraService calculadora, IWebHostEnvironment env, ILogger<MercadoPagoController> logger)
        {
            _service = service;
            _calculadora = calculadora;
            _env = env;
            _logger = logger;
        }

        // POST: api/mercadopago/checkout — gera o link de pagamento do repasse
        [HttpPost("checkout")]
        [Authorize]
        public async Task<ActionResult<MercadoPagoCheckoutResponseDTO>> Checkout([FromBody] MercadoPagoCheckoutDTO dto)
        {
            if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
                || !await _service.CanChargeAsync(userId, dto.ChurchId))
                return Forbid();

            return Ok(await _service.CreateCheckoutAsync(dto));
        }

        // POST: api/mercadopago/webhook — chamado pelo Mercado Pago (sem JWT; autenticado pela assinatura)
        [HttpPost("webhook")]
        [AllowAnonymous]
        public async Task<IActionResult> Webhook()
        {
            using var reader = new StreamReader(Request.Body);
            var raw = await reader.ReadToEndAsync();

            string? type = Request.Query["type"].FirstOrDefault() ?? Request.Query["topic"].FirstOrDefault();
            // data.id da query é o que entra no manifest da assinatura
            var queryDataId = Request.Query["data.id"].FirstOrDefault();
            var dataId = queryDataId ?? Request.Query["id"].FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(raw))
            {
                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    type ??= doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : null;
                    if (dataId == null && doc.RootElement.TryGetProperty("data", out var data)
                        && data.TryGetProperty("id", out var id))
                        dataId = id.ToString();
                }
                catch (JsonException) { /* corpo inválido: segue só com a query */ }
            }

            var secret = _service.WebhookSecret;
            if (string.IsNullOrWhiteSpace(secret))
            {
                if (!_env.IsDevelopment() && !_env.IsEnvironment("Testing"))
                {
                    _logger.LogError("MP_WEBHOOK_SECRET não configurado: webhook do Mercado Pago rejeitado.");
                    return Unauthorized();
                }
            }
            else if (!MercadoPagoService.IsValidSignature(
                Request.Headers["x-signature"].FirstOrDefault(),
                Request.Headers["x-request-id"].FirstOrDefault(),
                queryDataId,
                secret))
            {
                return Unauthorized();
            }

            if (type == "order" && !string.IsNullOrWhiteSpace(dataId))
            {
                await _calculadora.HandleOrderNotificationAsync(dataId);
                return Ok();
            }

            // Outros tópicos (merchant_order etc.) não interessam; 200 para o MP não reenviar
            if (type != "payment" || !long.TryParse(dataId, out var paymentId))
                return Ok();

            await _service.HandlePaymentNotificationAsync(paymentId);
            return Ok();
        }
    }
}
