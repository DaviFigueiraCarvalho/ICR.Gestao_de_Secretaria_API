using ICR.Application.DTOs;
using ICR.Infra;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace ICR.API.Controllers
{
    [ApiController]
    [Route("api/calculadora")]
    public class CalculadoraController : ControllerBase
    {
        private readonly CalculadoraService _service;
        private readonly MercadoPagoService _mp;
        private readonly IWebHostEnvironment _env;

        public CalculadoraController(CalculadoraService service, MercadoPagoService mp, IWebHostEnvironment env)
        {
            _service = service;
            _mp = mp;
            _env = env;
        }

        // POST: api/calculadora/repasse — calcula, cobra no Mercado Pago (Pix/cartão), cria o repasse e salva a calculadora
        [HttpPost("repasse")]
        [Authorize]
        public async Task<ActionResult<CalculadoraRepasseResponseDTO>> Repasse([FromBody] CalculadoraRepasseDTO dto)
        {
            if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
                || !await _mp.CanChargeAsync(userId, dto.ChurchId))
                return Forbid();

            // Dev: o e-mail do pagador é opcional (o Mercado Pago exige um; usa um de teste)
            if (_env.IsDevelopment() && string.IsNullOrWhiteSpace(dto.PayerEmail))
                dto.PayerEmail = "dev@example.com";

            return Ok(await _service.CriarAsync(dto));
        }

        // GET: api/calculadora/references?churchId=1 — só as referências que a igreja ainda não repassou
        [HttpGet("references")]
        [Authorize]
        public async Task<ActionResult<IEnumerable<ReferenciaPendenteDTO>>> ReferenciasPendentes(
            [FromQuery] long churchId,
            [FromQuery(Name = "pageNumber")] int pageNumber = 1,
            [FromQuery(Name = "pageQuantity")] int pageQuantity = 10)
        {
            if (!await CanCharge(churchId)) return Forbid();
            return Ok(await _service.ReferenciasPendentesAsync(churchId, pageNumber, pageQuantity));
        }

        // GET: api/calculadora/status?churchId=1&reference=4 — o repasse já foi registrado?
        [HttpGet("status")]
        [Authorize]
        public async Task<ActionResult<CalculadoraLinkStatusDTO>> Status([FromQuery] long churchId, [FromQuery] long reference)
        {
            if (!await CanCharge(churchId)) return Forbid();
            return Ok(await _service.StatusAsync(churchId, reference));
        }

        // POST: api/calculadora/link — gera o link de pagamento (válido 7 dias) para o tesoureiro pagar sem login
        [HttpPost("link")]
        [Authorize]
        public async Task<ActionResult<CalculadoraLinkResponseDTO>> CriarLink([FromBody] CalculadoraRepasseDTO dto)
        {
            if (!await CanCharge(dto.ChurchId)) return Forbid();
            return Ok(await _service.CriarLinkAsync(dto));
        }

        // GET: api/calculadora/link/{token} — dados do link (público: o token assinado é a credencial)
        [HttpGet("link/{token}")]
        [AllowAnonymous]
        public async Task<ActionResult<CalculadoraLinkInfoDTO>> LerLink(string token) =>
            Ok(await _service.LerLinkAsync(token));

        // GET: api/calculadora/link/{token}/status — o repasse já foi registrado?
        [HttpGet("link/{token}/status")]
        [AllowAnonymous]
        public async Task<ActionResult<CalculadoraLinkStatusDTO>> StatusLink(string token) =>
            Ok(await _service.StatusLinkAsync(token));

        // POST: api/calculadora/link/{token}/pagar — cobra no Mercado Pago (Pix/cartão) usando os valores do link
        [HttpPost("link/{token}/pagar")]
        [AllowAnonymous]
        public async Task<ActionResult<CalculadoraRepasseResponseDTO>> PagarLink(string token, [FromBody] CalculadoraLinkPagarDTO dto)
        {
            if (_env.IsDevelopment() && string.IsNullOrWhiteSpace(dto.PayerEmail))
                dto.PayerEmail = "dev@example.com";
            return Ok(await _service.PagarLinkAsync(token, dto));
        }

        // POST: api/calculadora/rascunho — guarda o cálculo pré-preenchido no cache do servidor e devolve o id da rota de pagamento
        [HttpPost("rascunho")]
        [Authorize]
        public async Task<ActionResult<CalculadoraRascunhoDTO>> CriarRascunho([FromBody] CalculadoraRepasseDTO dto)
        {
            if (!await CanCharge(dto.ChurchId)) return Forbid();
            return Ok(await _service.CriarRascunhoAsync(dto));
        }

        // GET: api/calculadora/rascunho/{id} — versão pré-preenchida (rota /repasses/pagar/{id} do sistema)
        [HttpGet("rascunho/{id:guid}")]
        [Authorize]
        public async Task<ActionResult<CalculadoraRascunhoDTO>> LerRascunho(Guid id)
        {
            if (!await CanCharge(_service.ChurchDoRascunho(id))) return Forbid();
            return Ok(await _service.LerRascunhoAsync(id));
        }

        // POST: api/calculadora/rascunho/{id}/pagar — checkout transparente (Pix/cartão); depois de pago vira repasse no banco
        [HttpPost("rascunho/{id:guid}/pagar")]
        [Authorize]
        public async Task<ActionResult<CalculadoraRepasseResponseDTO>> PagarRascunho(Guid id, [FromBody] CalculadoraLinkPagarDTO body)
        {
            if (!await CanCharge(_service.ChurchDoRascunho(id))) return Forbid();
            if (_env.IsDevelopment() && string.IsNullOrWhiteSpace(body.PayerEmail))
                body.PayerEmail = "dev@example.com";
            return Ok(await _service.PagarRascunhoAsync(id, body));
        }

        private async Task<bool> CanCharge(long churchId) =>
            long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            && await _mp.CanChargeAsync(userId, churchId);
    }
}
