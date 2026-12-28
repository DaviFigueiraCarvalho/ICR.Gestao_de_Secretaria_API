using ICR.Application.DTOs;
using ICR.Domain.Exceptions;
using ICR.Domain.Model.RepassAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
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
        private readonly RealtimeHub _hub;

        public CalculadoraService(HttpClient http, ConnectionContext db, IConfiguration config, ILogger<CalculadoraService> logger, RealtimeHub hub, IMemoryCache cache)
        {
            _http = http;
            _db = db;
            _config = config;
            _logger = logger;
            _hub = hub;
            _cache = cache;
        }

        private readonly IMemoryCache _cache;
        private static readonly TimeSpan RascunhoTtl = TimeSpan.FromDays(7);
        private static string Key(Guid id) => $"calc-rascunho:{id}";
        private record RascunhoCache(CalculadoraRepasseDTO Dto, DateTime ExpiresAt);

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

        public async Task<CalculadoraRepasseResponseDTO> CriarAsync(CalculadoraRepasseDTO dto, Guid? stagingId = null)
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

            if (dto.ValorManual is <= 0)
                throw new BusinessRuleException("O valor deve ser maior que zero");
            var (reserva, repasse) = dto.ValorManual is > 0 ? (0m, Round(dto.ValorManual.Value)) : Calcular(dto);
            var feeKey = method == "pix" ? "MP_FEE_PIX_PERCENT" : "MP_FEE_CARD_PERCENT";
            var fee = decimal.Parse(_config[feeKey] ?? (method == "pix" ? "0.99" : "4.98"), CultureInfo.InvariantCulture);
            var cobrado = Bruto(repasse, fee);
            var amount = cobrado.ToString("0.00", CultureInfo.InvariantCulture);

            object paymentMethod = method == "pix"
                ? new { id = "pix", type = "bank_transfer" }
                : new { id = dto.PaymentMethodId, type = "credit_card", token = dto.CardToken, installments = 1,
                    statement_descriptor = _config["MP_STATEMENT_DESCRIPTOR"] ?? "ICR REPASSE" }; // fatura do cartão, máx. 22 caracteres

            var paymentId = stagingId ?? Guid.NewGuid();
            var idempotencyKey = Guid.NewGuid().ToString();
            var reference = await _db.References.AsNoTracking().Where(r => r.Id == dto.Reference).Select(r => r.Name).FirstAsync();
            var body = new Dictionary<string, object>
            {
                ["type"] = "online",
                ["processing_mode"] = "automatic",
                ["capture_mode"] = "automatic_async", // compatível com 3DS
                ["total_amount"] = amount,
                ["external_reference"] = $"calc-{paymentId}",
                ["payer"] = new { email = dto.PayerEmail },
                ["items"] = new[]
                {
                    new { title = $"Repasse {reference} - {church.Name}", unit_price = amount, quantity = 1 },
                },
                ["transactions"] = new { payments = new[] { new { amount, payment_method = paymentMethod } } },
            };
            // ponytail: com "required" o 3DS pode devolver action_required (desafio) e o front ainda não trata; por isso opt-in.
            if (method == "card" && _config["MP_LIABILITY_SHIFT"] == "required")
                body["config"] = new { online = new { transaction_security = new { validation = "on_fraud_risk", liability_shift = "required" } } };

            var token = _config["MP_ACCESS_TOKEN"];
            if (string.IsNullOrWhiteSpace(token))
                throw new BusinessRuleException("Mercado Pago não configurado (defina MP_ACCESS_TOKEN)");

            using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/orders");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("X-Idempotency-Key", idempotencyKey);
            if (!string.IsNullOrWhiteSpace(dto.DeviceId)) request.Headers.Add("X-meli-session-id", dto.DeviceId);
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
        // O link carrega só o id (GUID impossível de adivinhar) de um cálculo guardado no cache da API.
        // Quem tem o link paga sem login, na outra aplicação (subdomínio da calculadora).

        /// <summary>Gera o link para o tesoureiro pagar. A autorização (quem pode cobrar a igreja) é do controller.</summary>
        public async Task<CalculadoraLinkResponseDTO> CriarLinkAsync(CalculadoraRepasseDTO dto)
        {
            var r = await CriarRascunhoAsync(dto);
            return new CalculadoraLinkResponseDTO { Token = r.Id.ToString(), ExpiresAt = r.ExpiresAt, Reserva = r.Reserva, ValorRepasse = r.ValorRepasse };
        }

        /// <summary>
        /// Guarda o cálculo pré-preenchido no cache do servidor (7 dias) e devolve o id da rota de pagamento.
        /// Nada vai para o banco aqui: o repasse e a calculadora só são gravados quando o pagamento é confirmado.
        /// </summary>
        public async Task<CalculadoraRascunhoDTO> CriarRascunhoAsync(CalculadoraRepasseDTO dto)
        {
            var valores = new[] { dto.Arrecadacao, dto.Aluguel, dto.Luz, dto.Agua, dto.MaterialLimpeza, dto.Iptu, dto.Internet, dto.Contador, dto.Alarme };
            if (valores.Any(v => v < 0))
                throw new BusinessRuleException("Os valores não podem ser negativos");
            if (dto.ValorManual is <= 0)
                throw new BusinessRuleException("O valor deve ser maior que zero");
            if (dto.ValorManual == null && dto.Arrecadacao <= 0)
                throw new BusinessRuleException("Informe a arrecadação do mês ou um valor manual");

            await ValidarIgrejaReferenciaAsync(dto.ChurchId, dto.Reference);
            // só os campos do cálculo ficam no rascunho (nada de dados de pagamento)
            var guarded = new CalculadoraRepasseDTO
            {
                ChurchId = dto.ChurchId, Reference = dto.Reference, Arrecadacao = dto.Arrecadacao, Aluguel = dto.Aluguel, Luz = dto.Luz,
                Agua = dto.Agua, MaterialLimpeza = dto.MaterialLimpeza, Iptu = dto.Iptu, Internet = dto.Internet,
                Contador = dto.Contador, Alarme = dto.Alarme, ValorManual = dto.ValorManual,
            };
            var id = Guid.NewGuid();
            var expires = DateTime.UtcNow.Add(RascunhoTtl);
            _cache.Set(Key(id), new RascunhoCache(guarded, expires), RascunhoTtl);
            return await MontarRascunhoAsync(id, guarded, expires);
        }

        public async Task<CalculadoraRascunhoDTO> LerRascunhoAsync(Guid id)
        {
            var r = LerCache(id);
            await ValidarIgrejaReferenciaAsync(r.Dto.ChurchId, r.Dto.Reference);
            return await MontarRascunhoAsync(id, r.Dto, r.ExpiresAt);
        }

        /// <summary>Igreja do rascunho (para checar a permissão antes de ler/pagar).</summary>
        public long ChurchDoRascunho(Guid id) => LerCache(id).Dto.ChurchId;

        public async Task<CalculadoraRepasseResponseDTO> PagarRascunhoAsync(Guid id, CalculadoraLinkPagarDTO body)
        {
            var d = LerCache(id).Dto;

            // O id do cálculo é também o id da cobrança pendente: evita duas orders para o mesmo cálculo
            var anterior = await _db.MercadoPagoPayments.FirstOrDefaultAsync(p => p.Id == id);
            if (anterior != null)
            {
                if (anterior.RegisteredAt == null && anterior.Status is not ("failed" or "canceled" or "expired" or "refunded"))
                    throw new BusinessRuleException("Já existe um pagamento em andamento para este cálculo");
                if (anterior.RegisteredAt == null) { _db.MercadoPagoPayments.Remove(anterior); await _db.SaveChangesAsync(); } // tentativa recusada: libera nova
            }

            d.Method = body.Method;
            d.PayerEmail = body.PayerEmail;
            d.CardToken = body.CardToken;
            d.PaymentMethodId = body.PaymentMethodId;
            d.DeviceId = body.DeviceId;
            // O cálculo continua no cache até o pagamento ser confirmado; aí vira repasse no banco e sai do cache
            return await CriarAsync(d, id);
        }

        private RascunhoCache LerCache(Guid id) =>
            _cache.TryGetValue(Key(id), out RascunhoCache? r) && r != null
                ? r : throw new NotFoundException("Este cálculo expirou ou não existe. Refaça o cálculo.");

        private async Task ValidarIgrejaReferenciaAsync(long churchId, long referenceId)
        {
            var church = await _db.Churches.AsNoTracking().FirstOrDefaultAsync(c => c.Id == churchId)
                ?? throw new NotFoundException($"A igreja de ID:{churchId} não existe");
            if (!church.IsActive)
                throw new BusinessRuleException("A igreja está desativada");
            if (!await _db.References.AnyAsync(r => r.Id == referenceId))
                throw new NotFoundException($"A referência de ID:{referenceId} não existe");
            await EnsureNotPaidAsync(churchId, referenceId);
        }

        private async Task<CalculadoraRascunhoDTO> MontarRascunhoAsync(Guid id, CalculadoraRepasseDTO d, DateTime expires)
        {
            var church = await _db.Churches.AsNoTracking().FirstAsync(c => c.Id == d.ChurchId);
            var reference = await _db.References.AsNoTracking().FirstAsync(r => r.Id == d.Reference);
            var (reserva, repasse) = d.ValorManual is > 0 ? (0m, Round(d.ValorManual.Value)) : Calcular(d);
            return new CalculadoraRascunhoDTO
            {
                Id = id, ChurchId = d.ChurchId, Reference = d.Reference, ChurchName = church.Name, ReferenceName = reference.Name,
                Arrecadacao = d.Arrecadacao, Aluguel = d.Aluguel, Luz = d.Luz, Agua = d.Agua, MaterialLimpeza = d.MaterialLimpeza,
                Iptu = d.Iptu, Internet = d.Internet, Contador = d.Contador, Alarme = d.Alarme,
                Reserva = reserva, ValorRepasse = repasse, Manual = d.ValorManual is > 0, ExpiresAt = expires,
            };
        }

        private sealed record Pago(long ChurchId, long Reference, long RepassId);
        private static string PagoKey(Guid id) => $"calc-pago:{id}";

        private static Guid ParseToken(string token) =>
            Guid.TryParse(token, out var id) ? id : throw new BusinessRuleException("Link de pagamento inválido");

        public async Task<CalculadoraLinkInfoDTO> LerLinkAsync(string token)
        {
            var id = ParseToken(token);
            if (!_cache.TryGetValue(Key(id), out RascunhoCache? _) && _cache.TryGetValue(PagoKey(id), out Pago? pago) && pago != null)
            {
                // já pago: o cálculo saiu do cache e virou repasse no banco
                var church = await _db.Churches.AsNoTracking().FirstAsync(c => c.Id == pago.ChurchId);
                var reference = await _db.References.AsNoTracking().FirstAsync(r => r.Id == pago.Reference);
                return new CalculadoraLinkInfoDTO { ChurchId = pago.ChurchId, Reference = pago.Reference, ChurchName = church.Name, ReferenceName = reference.Name, Paid = true };
            }
            var d = await LerRascunhoAsync(id);
            return new CalculadoraLinkInfoDTO
            {
                ChurchId = d.ChurchId, Reference = d.Reference, Arrecadacao = d.Arrecadacao, Aluguel = d.Aluguel, Luz = d.Luz, Agua = d.Agua,
                MaterialLimpeza = d.MaterialLimpeza, Iptu = d.Iptu, Internet = d.Internet, Contador = d.Contador, Alarme = d.Alarme,
                ChurchName = d.ChurchName, ReferenceName = d.ReferenceName, Reserva = d.Reserva, ValorRepasse = d.ValorRepasse,
                ExpiresAt = d.ExpiresAt, Paid = false,
            };
        }

        public Task<CalculadoraRepasseResponseDTO> PagarLinkAsync(string token, CalculadoraLinkPagarDTO body) =>
            PagarRascunhoAsync(ParseToken(token), body);

        public async Task<CalculadoraLinkStatusDTO> StatusLinkAsync(string token)
        {
            var id = ParseToken(token);
            if (_cache.TryGetValue(Key(id), out RascunhoCache? r) && r != null)
                return await StatusAsync(r.Dto.ChurchId, r.Dto.Reference);
            if (_cache.TryGetValue(PagoKey(id), out Pago? pago) && pago != null)
                return new CalculadoraLinkStatusDTO { Paid = true, RepassId = pago.RepassId };
            throw new NotFoundException("Este link expirou ou não existe.");
        }

        /// <summary>O repasse dessa igreja/referência já foi registrado? (usado para esperar a confirmação do Pix)</summary>
        public async Task<CalculadoraLinkStatusDTO> StatusAsync(long churchId, long referenceId)
        {
            Task<long?> Find() => _db.Repasses.AsNoTracking().Where(r => r.ChurchId == churchId && r.ReferenceId == referenceId)
                .Select(r => (long?)r.Id).FirstOrDefaultAsync();

            var id = await Find();
            if (id == null)
            {
                // Não depende só do webhook (que não chega em localhost/atrasa): consulta no MP as orders ainda pendentes
                var orders = await _db.MercadoPagoPayments.AsNoTracking()
                    .Where(p => p.ChurchId == churchId && p.ReferenceId == referenceId && p.OrderId != null && p.RegisteredAt == null)
                    .OrderByDescending(p => p.CreatedAt).Select(p => p.OrderId!).Take(3).ToListAsync();
                foreach (var orderId in orders)
                {
                    try { await HandleOrderNotificationAsync(orderId); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Falha ao consultar a order {Id} no Mercado Pago", orderId); }
                }
                id = await Find();
            }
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
            if (paid <= 0) return;
            // Pagou menos que o cobrado: registra assim mesmo, pelo valor exato pago
            if (paid < cobrado)
                _logger.LogWarning("Order {Id} paga com {Paid} < cobrado {Amount}; repasse registrado pelo valor pago.", orderId, paid, cobrado);
            await RegisterAsync(pending.Id, paid < cobrado ? paid : null);
        }

        /// <summary>Pagamento confirmado: cria/soma o Repass e salva a Calculadora com o RepassId. Idempotente.</summary>
        private async Task<long?> RegisterAsync(Guid paymentId, decimal? valorParcial = null)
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
            var valorRepasse = valorParcial ?? p.Repasse;

            // Soma ao repasse existente da igreja/referência (igual ao fluxo do checkout) ou cria um novo
            var repass = await _db.Repasses.FirstOrDefaultAsync(r => r.ChurchId == pending.ChurchId && r.ReferenceId == pending.ReferenceId);
            if (repass == null)
                _db.Repasses.Add(repass = new Repass(pending.ChurchId, pending.ReferenceId, valorRepasse));
            else
                repass.SetAmount(repass.Amount + valorRepasse);

            // Valor digitado à mão não passa pela calculadora: só o repasse é registrado
            if (d.ValorManual == null)
            _db.Calculadoras.Add(new Calculadora
            {
                Repass = repass,
                Arrecadacao = d.Arrecadacao, Aluguel = d.Aluguel, Luz = d.Luz, Agua = d.Agua,
                MaterialLimpeza = d.MaterialLimpeza, Iptu = d.Iptu, Internet = d.Internet,
                Contador = d.Contador, Alarme = d.Alarme, Reserva = p.Reserva,
                ValorRepasse = valorRepasse, ValorCobrado = valorParcial ?? p.Cobrado, MetodoPagamento = p.Metodo,
                MercadoPagoOrderId = pending.OrderId, MercadoPagoStatus = "processed",
            });
            // Pago: o cálculo pendente (Payload) deixa de existir; o que vale agora são o repasse e a calculadora
            _db.MercadoPagoPayments.Remove(pending);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            // Pago: sai do cache e fica só um marcador (7 dias) para o link mostrar "já pago"
            _cache.Remove(Key(pending.Id));
            _cache.Set(PagoKey(pending.Id), new Pago(pending.ChurchId, pending.ReferenceId, repass.Id), RascunhoTtl);
            _hub.Publish("repasses", "calculadora");
            return repass.Id;
        }
    }
}
