using ICR.Application.DTOs;
using ICR.Domain.Exceptions;
using ICR.Domain.Model.RepassAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ICR.Infra
{
    /// <summary>
    /// Calculadora de repasse + cobrança via Mercado Pago Orders (checkout transparente, Pix ou cartão à vista).
    /// Config: MP_ACCESS_TOKEN, MP_FEE_PIX_PERCENT (padrão 0.99), MP_FEE_CARD_PERCENT (padrão 4.98).
    /// </summary>
    public class CalculadoraService
    {
        private readonly HttpClient _http;
        private readonly ConnectionContext _db;
        private readonly IConfiguration _config;
        private readonly ILogger<CalculadoraService> _logger;

        public CalculadoraService(HttpClient http, ConnectionContext db, IConfiguration config, ILogger<CalculadoraService> logger)
        {
            _http = http;
            _db = db;
            _config = config;
            _logger = logger;
        }

        /// <summary>Mesma lógica da planilha: min(saldo, 15% da arrecadação), no mínimo 150.</summary>
        public static (decimal Reserva, decimal Repasse) Calcular(CalculadoraValoresDTO d)
        {
            var reserva = d.Arrecadacao * 0.2m;
            var custos = d.Aluguel + d.Luz + d.Agua + d.MaterialLimpeza + d.Iptu + d.Internet + d.Contador + d.Alarme + reserva;
            var repasse = Math.Max(Math.Min(d.Arrecadacao - custos, d.Arrecadacao * 0.15m), 150m);
            return (Round(reserva), Round(repasse));
        }

        /// <summary>Valor bruto para que, descontada a taxa percentual, sobre exatamente o líquido (arredonda p/ cima).</summary>
        public static decimal Bruto(decimal liquido, decimal taxaPercent) =>
            Math.Ceiling(liquido / (1 - taxaPercent / 100m) * 100m) / 100m;

        private static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        public async Task<CalculadoraRepasseResponseDTO> CriarAsync(CalculadoraRepasseDTO dto)
        {
            var valores = new[] { dto.Arrecadacao, dto.Aluguel, dto.Luz, dto.Agua, dto.MaterialLimpeza, dto.Iptu, dto.Internet, dto.Contador, dto.Alarme };
            if (dto.Arrecadacao < 0)
                throw new BusinessRuleException("A arrecadação não pode ser negativa");
            if (valores.Any(v => v < 0))
                throw new BusinessRuleException("Os valores não podem ser negativos");
            if (string.IsNullOrWhiteSpace(dto.PayerEmail))
                throw new BusinessRuleException("Informe o e-mail do pagador");

            var method = dto.Method?.ToLowerInvariant();
            if (method is not ("pix" or "card"))
                throw new BusinessRuleException("Forma de pagamento inválida (use pix ou card)");
            if (method == "card" && (string.IsNullOrWhiteSpace(dto.CardToken) || string.IsNullOrWhiteSpace(dto.PaymentMethodId)))
                throw new BusinessRuleException("Cartão exige CardToken e PaymentMethodId");

            var church = await _db.Churches.AsNoTracking().FirstOrDefaultAsync(c => c.Id == dto.ChurchId)
                ?? throw new NotFoundException($"A igreja de ID:{dto.ChurchId} não existe");
            if (!church.IsActive)
                throw new BusinessRuleException("A igreja está desativada");
            if (!await _db.References.AnyAsync(r => r.Id == dto.Reference))
                throw new NotFoundException($"A referência de ID:{dto.Reference} não existe");
            await EnsureNotPaidAsync(dto.ChurchId, dto.Reference);

            var (reserva, repasse) = Calcular(dto);
            var feeKey = method == "pix" ? "MP_FEE_PIX_PERCENT" : "MP_FEE_CARD_PERCENT";
            var fee = decimal.Parse(_config[feeKey] ?? (method == "pix" ? "0.99" : "4.98"), CultureInfo.InvariantCulture);
            var cobrado = Bruto(repasse, fee);
            var amount = cobrado.ToString("0.00", CultureInfo.InvariantCulture);

            object paymentMethod = method == "pix"
                ? new { id = "pix", type = "bank_transfer" }
                : new { id = dto.PaymentMethodId, type = "credit_card", token = dto.CardToken, installments = 1 };

            var paymentId = Guid.NewGuid();
            var idempotencyKey = paymentId.ToString();
            var body = new
            {
                type = "online",
                processing_mode = "automatic",
                total_amount = amount,
                external_reference = $"calc-{paymentId}",
                payer = new { email = dto.PayerEmail },
                transactions = new { payments = new[] { new { amount, payment_method = paymentMethod } } },
            };

            var token = _config["MP_ACCESS_TOKEN"];
            if (string.IsNullOrWhiteSpace(token))
                throw new BusinessRuleException("Mercado Pago não configurado (defina MP_ACCESS_TOKEN)");

            using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/orders");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("X-Idempotency-Key", idempotencyKey);
            request.Content = JsonContent.Create(body);

            using var response = await _http.SendAsync(request);
            var json = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Mercado Pago recusou a order ({Status}): {Body}", (int)response.StatusCode, json);
                throw new BusinessRuleException("Não foi possível criar o pagamento no Mercado Pago");
            }

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var orderId = root.GetProperty("id").GetString()!;
            var status = root.TryGetProperty("status", out var st) ? st.GetString() ?? "unknown" : "unknown";
            if (status is "failed" or "canceled" or "expired" or "refunded")
                throw new BusinessRuleException("Pagamento recusado pelo Mercado Pago");

            string? qr = null, qrBase64 = null, ticket = null;
            if (root.TryGetProperty("transactions", out var tr) && tr.TryGetProperty("payments", out var pays) && pays.GetArrayLength() > 0
                && pays[0].TryGetProperty("payment_method", out var pm))
            {
                qr = pm.TryGetProperty("qr_code", out var a) ? a.GetString() : null;
                qrBase64 = pm.TryGetProperty("qr_code_base64", out var b) ? b.GetString() : null;
                ticket = pm.TryGetProperty("ticket_url", out var c) ? c.GetString() : null;
            }

            // Nada de repasse/calculadora ainda: só guarda o cálculo pendente até o MP confirmar o pagamento
            dto.CardToken = null;
            var pending = new MercadoPagoPayment
            {
                Id = paymentId, ChurchId = church.Id, ReferenceId = dto.Reference, Amount = repasse,
                OrderId = orderId, Status = status,
                Payload = JsonSerializer.Serialize(new Pendente(dto, reserva, repasse, cobrado, method)),
            };
            _db.MercadoPagoPayments.Add(pending);
            await _db.SaveChangesAsync();

            long? repassId = null;
            if (status == "processed") repassId = await RegisterAsync(pending.Id);

            return new CalculadoraRepasseResponseDTO
            {
                PaymentId = pending.Id, RepassId = repassId, Reserva = reserva, ValorRepasse = repasse,
                ValorCobrado = cobrado, MercadoPagoOrderId = orderId, Status = status,
                PixQrCode = qr, PixQrCodeBase64 = qrBase64, TicketUrl = ticket,
            };
        }

        // ───────────── Referências pendentes / repasse duplicado ─────────────

        /// <summary>Referências que a igreja ainda NÃO repassou, da mais recente para a mais antiga.</summary>
        public async Task<List<ReferenciaPendenteDTO>> ReferenciasPendentesAsync(long churchId, int page, int quantity)
        {
            page = Math.Max(page, 1);
            quantity = Math.Clamp(quantity, 1, 100);
            return await _db.References.AsNoTracking()
                .Where(r => !_db.Repasses.Any(p => p.ChurchId == churchId && p.ReferenceId == r.Id))
                .OrderByDescending(r => r.CompetenceDate)
                .Skip((page - 1) * quantity).Take(quantity)
                .Select(r => new ReferenciaPendenteDTO { Id = r.Id, Name = r.Name, CompetenceDate = r.CompetenceDate })
                .ToListAsync();
        }

        private async Task EnsureNotPaidAsync(long churchId, long referenceId)
        {
            if (await _db.Repasses.AnyAsync(r => r.ChurchId == churchId && r.ReferenceId == referenceId))
                throw new BusinessRuleException("Esta igreja já repassou esta referência");
        }

        // ───────────── Link de pagamento (sem login) ─────────────
        // O link é um token assinado (HMAC-SHA256 com JWT_KEY) que carrega igreja, referência, valores e validade.
        // Não há tabela nova: adulterar qualquer valor invalida a assinatura.

        private const int LinkValidityDays = 7;
        private sealed record LinkPayload(long C, long R, decimal[] V, long E);

        private byte[] LinkKey()
        {
            var secret = _config["JWT_KEY"];
            if (string.IsNullOrWhiteSpace(secret))
                throw new BusinessRuleException("Chave de assinatura do link não configurada (JWT_KEY)");
            return Encoding.UTF8.GetBytes(secret);
        }

        private string SignLink(LinkPayload payload)
        {
            var body = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload));
            var sig = Base64Url.EncodeToString(HMACSHA256.HashData(LinkKey(), Encoding.ASCII.GetBytes(body)));
            return $"{body}.{sig}";
        }

        private LinkPayload VerifyLink(string token)
        {
            var invalid = new BusinessRuleException("Link de pagamento inválido");
            var parts = (token ?? string.Empty).Split('.');
            if (parts.Length != 2) throw invalid;
            try
            {
                var expected = HMACSHA256.HashData(LinkKey(), Encoding.ASCII.GetBytes(parts[0]));
                if (!CryptographicOperations.FixedTimeEquals(expected, Base64Url.DecodeFromChars(parts[1]))) throw invalid;
                var payload = JsonSerializer.Deserialize<LinkPayload>(Base64Url.DecodeFromChars(parts[0]));
                if (payload?.V is not { Length: 9 }) throw invalid;
                if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > payload.E)
                    throw new BusinessRuleException("Este link expirou. Peça um novo à federação.");
                return payload;
            }
            catch (Exception ex) when (ex is FormatException or JsonException) { throw invalid; }
        }

        private static CalculadoraValoresDTO ToValores(LinkPayload p) => new()
        {
            ChurchId = p.C, Reference = p.R, Arrecadacao = p.V[0], Aluguel = p.V[1], Luz = p.V[2], Agua = p.V[3],
            MaterialLimpeza = p.V[4], Iptu = p.V[5], Internet = p.V[6], Contador = p.V[7], Alarme = p.V[8],
        };

        /// <summary>Gera o link para o tesoureiro pagar. A autorização (quem pode cobrar a igreja) é do controller.</summary>
        public async Task<CalculadoraLinkResponseDTO> CriarLinkAsync(CalculadoraValoresDTO dto)
        {
            var valores = new[] { dto.Arrecadacao, dto.Aluguel, dto.Luz, dto.Agua, dto.MaterialLimpeza, dto.Iptu, dto.Internet, dto.Contador, dto.Alarme };
            if (dto.Arrecadacao < 0)
                throw new BusinessRuleException("A arrecadação não pode ser negativa");
            if (valores.Any(v => v < 0))
                throw new BusinessRuleException("Os valores não podem ser negativos");

            var church = await _db.Churches.AsNoTracking().FirstOrDefaultAsync(c => c.Id == dto.ChurchId)
                ?? throw new NotFoundException($"A igreja de ID:{dto.ChurchId} não existe");
            if (!church.IsActive)
                throw new BusinessRuleException("A igreja está desativada");
            if (!await _db.References.AnyAsync(r => r.Id == dto.Reference))
                throw new NotFoundException($"A referência de ID:{dto.Reference} não existe");
            await EnsureNotPaidAsync(dto.ChurchId, dto.Reference);

            var (reserva, repasse) = Calcular(dto);
            var expires = DateTimeOffset.UtcNow.AddDays(LinkValidityDays);
            var token = SignLink(new LinkPayload(dto.ChurchId, dto.Reference, valores, expires.ToUnixTimeSeconds()));
            return new CalculadoraLinkResponseDTO { Token = token, ExpiresAt = expires.UtcDateTime, Reserva = reserva, ValorRepasse = repasse };
        }

        public async Task<CalculadoraLinkInfoDTO> LerLinkAsync(string token)
        {
            var p = VerifyLink(token);
            var v = ToValores(p);
            var church = await _db.Churches.AsNoTracking().FirstOrDefaultAsync(c => c.Id == p.C)
                ?? throw new NotFoundException("Igreja do link não encontrada");
            var reference = await _db.References.AsNoTracking().FirstOrDefaultAsync(r => r.Id == p.R)
                ?? throw new NotFoundException("Referência do link não encontrada");
            var (reserva, repasse) = Calcular(v);
            return new CalculadoraLinkInfoDTO
            {
                ChurchId = p.C, Reference = p.R, Arrecadacao = v.Arrecadacao, Aluguel = v.Aluguel, Luz = v.Luz, Agua = v.Agua,
                MaterialLimpeza = v.MaterialLimpeza, Iptu = v.Iptu, Internet = v.Internet, Contador = v.Contador, Alarme = v.Alarme,
                ChurchName = church.Name, ReferenceName = reference.Name, Reserva = reserva, ValorRepasse = repasse,
                ExpiresAt = DateTimeOffset.FromUnixTimeSeconds(p.E).UtcDateTime,
                Paid = await _db.Repasses.AnyAsync(r => r.ChurchId == p.C && r.ReferenceId == p.R),
            };
        }

        public async Task<CalculadoraRepasseResponseDTO> PagarLinkAsync(string token, CalculadoraLinkPagarDTO body)
        {
            var v = ToValores(VerifyLink(token));
            return await CriarAsync(new CalculadoraRepasseDTO
            {
                ChurchId = v.ChurchId, Reference = v.Reference, Arrecadacao = v.Arrecadacao, Aluguel = v.Aluguel, Luz = v.Luz,
                Agua = v.Agua, MaterialLimpeza = v.MaterialLimpeza, Iptu = v.Iptu, Internet = v.Internet, Contador = v.Contador,
                Alarme = v.Alarme, Method = body.Method, PayerEmail = body.PayerEmail, CardToken = body.CardToken,
                PaymentMethodId = body.PaymentMethodId,
            });
        }

        public Task<CalculadoraLinkStatusDTO> StatusLinkAsync(string token)
        {
            var p = VerifyLink(token);
            return StatusAsync(p.C, p.R);
        }

        /// <summary>O repasse dessa igreja/referência já foi registrado? (usado para esperar a confirmação do Pix)</summary>
        public async Task<CalculadoraLinkStatusDTO> StatusAsync(long churchId, long referenceId)
        {
            var id = await _db.Repasses.AsNoTracking().Where(r => r.ChurchId == churchId && r.ReferenceId == referenceId)
                .Select(r => (long?)r.Id).FirstOrDefaultAsync();
            return new CalculadoraLinkStatusDTO { Paid = id != null, RepassId = id };
        }

        private record Pendente(CalculadoraRepasseDTO Dto, decimal Reserva, decimal Repasse, decimal Cobrado, string Metodo);

        /// <summary>Webhook de order: confirma na API do Mercado Pago (não confia no corpo). Pago → segue o fluxo; recusado → aborta.</summary>
        public async Task HandleOrderNotificationAsync(string orderId)
        {
            var pending = await _db.MercadoPagoPayments.FirstOrDefaultAsync(p => p.OrderId == orderId);
            if (pending == null) return;

            using var request = new HttpRequestMessage(HttpMethod.Get, $"/v1/orders/{Uri.EscapeDataString(orderId)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _config["MP_ACCESS_TOKEN"]);
            using var response = await _http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode >= 500)
                    throw new HttpRequestException($"Mercado Pago indisponível ({(int)response.StatusCode})");
                _logger.LogWarning("Order {Id} não encontrada no Mercado Pago ({Status})", orderId, (int)response.StatusCode);
                return;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            var status = root.GetProperty("status").GetString() ?? "unknown";
            var paid = root.TryGetProperty("total_paid_amount", out var tp) && tp.ValueKind == JsonValueKind.String
                ? decimal.Parse(tp.GetString()!, CultureInfo.InvariantCulture) : 0m;

            pending.Status = status;
            await _db.SaveChangesAsync();

            // Qualquer status que não seja "processed" (failed, canceled, expired...) não cria nada
            if (status != "processed") return;
            var cobrado = JsonSerializer.Deserialize<Pendente>(pending.Payload!)!.Cobrado;
            if (paid < cobrado)
            {
                _logger.LogWarning("Order {Id} paga com {Paid} < cobrado {Amount}; repasse NÃO registrado.", orderId, paid, cobrado);
                return;
            }
            await RegisterAsync(pending.Id);
        }

        /// <summary>Pagamento confirmado: cria/soma o Repass e salva a Calculadora com o RepassId. Idempotente.</summary>
        private async Task<long?> RegisterAsync(Guid paymentId)
        {
            await using var tx = await _db.Database.BeginTransactionAsync();

            // Só a primeira confirmação "ganha" o claim; reenvios viram no-op
            var claimed = await _db.MercadoPagoPayments
                .Where(p => p.Id == paymentId && p.RegisteredAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.RegisteredAt, DateTime.UtcNow));
            if (claimed == 0) return null;

            _db.ChangeTracker.Clear();
            var pending = await _db.MercadoPagoPayments.FirstAsync(p => p.Id == paymentId);
            var p = JsonSerializer.Deserialize<Pendente>(pending.Payload!)!;
            var d = p.Dto;

            // Soma ao repasse existente da igreja/referência (igual ao fluxo do checkout) ou cria um novo
            var repass = await _db.Repasses.FirstOrDefaultAsync(r => r.ChurchId == pending.ChurchId && r.ReferenceId == pending.ReferenceId);
            if (repass == null)
                _db.Repasses.Add(repass = new Repass(pending.ChurchId, pending.ReferenceId, p.Repasse));
            else
                repass.SetAmount(repass.Amount + p.Repasse);

            _db.Calculadoras.Add(new Calculadora
            {
                Repass = repass,
                Arrecadacao = d.Arrecadacao, Aluguel = d.Aluguel, Luz = d.Luz, Agua = d.Agua,
                MaterialLimpeza = d.MaterialLimpeza, Iptu = d.Iptu, Internet = d.Internet,
                Contador = d.Contador, Alarme = d.Alarme, Reserva = p.Reserva,
                ValorRepasse = p.Repasse, ValorCobrado = p.Cobrado, MetodoPagamento = p.Metodo,
                MercadoPagoOrderId = pending.OrderId, MercadoPagoStatus = "processed",
            });
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return repass.Id;
        }
    }
}
