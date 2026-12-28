using ICR.API.Authorization;
using ICR.Application.DTOs;
using ICR.Infra.Data.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using UserModel = ICR.Domain.Model.UserRoleAgreggate.User;

namespace ICR.API.Controllers
{
    [ApiController]
    [Route("api/v1/access-requests")]
    [Authorize]
    [AuthorizeScope(UserModel.UserScope.NATIONAL)]
    public class AccessRequestController : ControllerBase
    {
        private readonly AccessRequestRepository _repository;

        public AccessRequestController(AccessRequestRepository repository) => _repository = repository;

        // ===== PÚBLICO (tela de login) =====

        [HttpGet("candidates")]
        [AllowAnonymous]
        [EnableRateLimiting("Cadastro")]
        public async Task<IActionResult> Candidates([FromQuery] string? name) =>
            Ok(await _repository.SearchCandidatesAsync(name));

        [HttpPost]
        [AllowAnonymous]
        [EnableRateLimiting("Cadastro")]
        public async Task<IActionResult> Create([FromBody] AccessRequestCreateDTO dto)
        {
            await _repository.RequestAsync(dto.MemberId, dto.Phone);
            return NoContent();
        }

        [HttpGet("churches")]
        [AllowAnonymous]
        [EnableRateLimiting("Cadastro")]
        public async Task<IActionResult> Churches() => Ok(await _repository.GetChurchOptionsAsync());

        [HttpPost("new-family")]
        [AllowAnonymous]
        [EnableRateLimiting("Cadastro")]
        public async Task<IActionResult> CreateNewFamily([FromBody] NewFamilyRequestDTO dto)
        {
            await _repository.RequestNewFamilyAsync(dto);
            return NoContent();
        }

        // ===== APROVAÇÃO =====

        [HttpGet]
        public async Task<IActionResult> Pending() => Ok(await _repository.GetPendingAsync());

        [HttpPost("{id:long}/approve")]
        public async Task<IActionResult> Approve(long id, [FromBody] AccessApprovalDTO? approval = null)
        {
            var credentials = await _repository.ApproveAsync(id, approval?.MemberId);
            return credentials == null ? NotFound() : Ok(credentials);
        }

        [HttpDelete("{id:long}")]
        public IActionResult Reject(long id) => _repository.Reject(id) ? NoContent() : NotFound();
    }
}
