using ICR.Application.DTOs;
using ICR.Domain.Exceptions;
using ICR.Domain.Model.RepassAggregate;
using ICR.Domain.Model.UserRoleAgreggate;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ICR.Infra
{
    /// <summary>
    /// Repasse automático via Mercado Pago (Checkout Pro):
    /// 1) cria a cobrança (preference) da igreja/referência;
    /// 2) o webhook confirma o pagamento direto na API do Mercado Pago e registra o Repass.
    /// Config: MP_ACCESS_TOKEN, MP_WEBHOOK_SECRET, API_PUBLIC_URL (webhook), FRONTEND_URL (retorno).
    /// </summary>
    public class MercadoPagoService
    {
        private readonly HttpClient _http;
        private readonly ConnectionContext _db;
        private readonly IConfiguration _config;
        private readonly ILogger<MercadoPagoService> _logger;

        public MercadoPagoService(HttpClient http, ConnectionContext db, IConfiguration config, ILogger<MercadoPagoService> logger)
        {
            _http = http;
            _db = db;
            _config = config;
            _logger = logger;
        }

        public string? WebhookSecret => _config["MP_WEBHOOK_SECRET"];

        /// <summary>NATIONAL cobra qualquer igreja; FEDERATION as da sua federação; CHURCH só a própria.</summary>
        public async Task<bool> CanChargeAsync(long userId, long churchId)
        {
            var user = await _db.Users.AsNoTracking()
                .Include(u => u.Member).ThenInclude(m => m!.Family).ThenInclude(f => f!.Church)
                .FirstOrDefaultAsync(u => u.Id == userId);
            if (user == null) return false;
            if (user.Scope == User.UserScope.NATIONAL) return true;

            var own = user.Member?.Family?.Church;
            if (own == null) return false;
            if (user.Scope == User.UserScope.CHURCH) return own.Id == churchId;

            var federationId = await _db.Churches.AsNoTracking()
                .Where(c => c.Id == churchId).Select(c => (long?)c.FederationId).FirstOrDefaultAsync();
            return federationId == own.FederationId;
        }

        public async Task<MercadoPagoCheckoutResponseDTO> CreateCheckoutAsync(MercadoPagoCheckoutDTO dto)
        {
            if (dto.Amount <= 0)
                throw new BusinessRuleException("O valor do repasse deve ser maior que zero");

            var church = await _db.Churches.AsNoTracking().FirstOrDefaultAsync(c => c.Id == dto.ChurchId)
                ?? throw new NotFoundException($"A igreja de ID:{dto.ChurchId} não existe");
            if (!church.IsActive)
                throw new BusinessRuleException("A igreja está desativada");
            var reference = await _db.References.AsNoTracking().FirstOrDefaultAsync(r => r.Id == dto.Reference)
                ?? throw new NotFoundException($"A referência de ID:{dto.Reference} não existe");

            var payment = new MercadoPagoPayment
            {
                ChurchId = church.Id,
                ReferenceId = reference.Id,
                Amount = Math.Round(dto.Amount, 2),
            };

            var body = new Dictionary<string, object>
            {
                ["items"] = new[]
                {
                    new
                    {
                        id = $"repass-{church.Id}-{reference.Id}",
                        title = $"Repasse {reference.Name} - {church.Name}",
                        quantity = 1,
                        currency_id = "BRL",
                        unit_price = payment.Amount,
                    }
                },
                ["external_reference"] = payment.Id.ToString(),
                ["statement_descriptor"] = _config["MP_STATEMENT_DESCRIPTOR"] ?? "ICR REPASSE",
            };

            var apiUrl = _config["API_PUBLIC_URL"]?.TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(apiUrl))
                body["notification_url"] = $"{apiUrl}/api/mercadopago/webhook";

            var frontUrl = _config["FRONTEND_URL"]?.TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(frontUrl))
            {
                body["back_urls"] = new
                {
                    success = $"{frontUrl}/repasses?mp=success",
                    pending = $"{frontUrl}/repasses?mp=pending",
                    failure = $"{frontUrl}/repasses?mp=failure",
                };
                // O Mercado Pago só aceita auto_return com back_urls https
                if (frontUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    body["auto_return"] = "approved";
            }

            using var request = BuildRequest(HttpMethod.Post, "/checkout/preferences");
            request.Headers.Add("X-Idempotency-Key", payment.Id.ToString());
            request.Content = JsonContent.Create(body);

            using var response = await _http.SendAsync(request);
            var json = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Mercado Pago recusou a criação da cobrança ({Status}): {Body}", (int)response.StatusCode, json);
                throw new BusinessRuleException("Não foi possível criar a cobrança no Mercado Pago");
            }

            using var doc = JsonDocument.Parse(json);
            payment.PreferenceId = doc.RootElement.GetProperty("id").GetString();
            payment.CheckoutUrl = doc.RootElement.GetProperty("init_point").GetString();

            _db.MercadoPagoPayments.Add(payment);
            await _db.SaveChangesAsync();

            return new MercadoPagoCheckoutResponseDTO { PaymentId = payment.Id, CheckoutUrl = payment.CheckoutUrl! };
        }

        /// <summary>
        /// Processa a notificação de um pagamento. Nunca confia no corpo do webhook:
        /// consulta o pagamento na API do Mercado Pago antes de registrar.
        /// </summary>
        public async Task HandlePaymentNotificationAsync(long mercadoPagoPaymentId)
        {
            using var request = BuildRequest(HttpMethod.Get, $"/v1/payments/{mercadoPagoPaymentId}");
            using var response = await _http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                // 5xx/timeouts: erro para o Mercado Pago reenviar a notificação depois
                if ((int)response.StatusCode >= 500)
                    throw new HttpRequestException($"Mercado Pago indisponível ({(int)response.StatusCode})");
                _logger.LogWarning("Pagamento {Id} não encontrado no Mercado Pago ({Status})", mercadoPagoPaymentId, (int)response.StatusCode);
                return;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            var status = root.GetProperty("status").GetString() ?? "unknown";
            var externalReference = root.TryGetProperty("external_reference", out var er) ? er.GetString() : null;
            var paid = root.TryGetProperty("transaction_amount", out var ta) && ta.ValueKind == JsonValueKind.Number
                ? ta.GetDecimal() : 0m;

            // Pagamento que não nasceu de uma cobrança nossa (ex.: outra integração na mesma conta)
            if (!Guid.TryParse(externalReference, out var paymentId)) return;
            var payment = await _db.MercadoPagoPayments.FirstOrDefaultAsync(p => p.Id == paymentId);
            if (payment == null) return;

            payment.MercadoPagoPaymentId = mercadoPagoPaymentId;
            payment.Status = status;
            await _db.SaveChangesAsync();

            if (status != "approved")
            {
                if (payment.RegisteredAt != null && status is "refunded" or "charged_back")
                    _logger.LogWarning("Pagamento {Id} ({Status}) já havia sido registrado como repasse; revisar manualmente.", paymentId, status);
                return;
            }

            if (paid < payment.Amount)
            {
                _logger.LogWarning("Pagamento {Id} aprovado com valor {Paid} menor que o cobrado {Amount}; repasse NÃO registrado.", paymentId, paid, payment.Amount);
                return;
            }

            await RegisterRepassAsync(payment);
        }

        private async Task RegisterRepassAsync(MercadoPagoPayment payment)
        {
            await using var tx = await _db.Database.BeginTransactionAsync();

            // Só o primeiro webhook "ganha" o claim; reenvios concorrentes ou repetidos viram no-op
            var claimed = await _db.MercadoPagoPayments
                .Where(p => p.Id == payment.Id && p.RegisteredAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.RegisteredAt, DateTime.UtcNow));
            if (claimed == 0) return;

            // Soma ao repasse já existente da igreja/referência (ex.: complemento de um valor lançado à mão)
            var updated = await _db.Repasses
                .Where(r => r.ChurchId == payment.ChurchId && r.ReferenceId == payment.ReferenceId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Amount, r => r.Amount + payment.Amount));
            if (updated == 0)
            {
                // ponytail: sem unique (igreja, referência) no schema; dois primeiros pagamentos simultâneos
                // podem gerar 2 linhas (o resumo usa o Max por igreja). Adicionar índice único se virar problema.
                _db.Repasses.Add(new Repass(payment.ChurchId, payment.ReferenceId, payment.Amount));
                await _db.SaveChangesAsync();
            }

            await tx.CommitAsync();
            _logger.LogInformation("Repasse registrado via Mercado Pago: igreja {Church}, referência {Reference}, valor {Amount}",
                payment.ChurchId, payment.ReferenceId, payment.Amount);
        }

        /// <summary>
        /// Valida o header x-signature (HMAC-SHA256 do manifest "id:{data.id};request-id:{x-request-id};ts:{ts};").
        /// </summary>
        public static bool IsValidSignature(string? xSignature, string? xRequestId, string? dataId, string secret)
        {
            if (string.IsNullOrWhiteSpace(xSignature) || string.IsNullOrEmpty(secret)) return false;

            string? ts = null, v1 = null;
            foreach (var part in xSignature.Split(','))
            {
                var kv = part.Split('=', 2);
                if (kv.Length != 2) continue;
                if (kv[0].Trim() == "ts") ts = kv[1].Trim();
                else if (kv[0].Trim() == "v1") v1 = kv[1].Trim();
            }
            if (ts == null || v1 == null) return false;

            var manifest = new StringBuilder();
            if (!string.IsNullOrEmpty(dataId)) manifest.Append(CultureInfo.InvariantCulture, $"id:{dataId.ToLowerInvariant()};");
            if (!string.IsNullOrEmpty(xRequestId)) manifest.Append(CultureInfo.InvariantCulture, $"request-id:{xRequestId};");
            manifest.Append(CultureInfo.InvariantCulture, $"ts:{ts};");

            var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(manifest.ToString()));
            var expected = Convert.ToHexString(hash).ToLowerInvariant();
            return CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(v1.ToLowerInvariant()));
        }

        private HttpRequestMessage BuildRequest(HttpMethod method, string path)
        {
            var token = _config["MP_ACCESS_TOKEN"];
            if (string.IsNullOrWhiteSpace(token))
                throw new BusinessRuleException("Mercado Pago não configurado (defina MP_ACCESS_TOKEN)");

            var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return request;
        }
    }
}
