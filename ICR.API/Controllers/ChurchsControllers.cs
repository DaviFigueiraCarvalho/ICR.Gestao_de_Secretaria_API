using ICR.API.Authorization;
using ICR.Application.DTOs;
using ICR.Domain.Model.ChurchAggregate;
using ICR.Domain.Model.UserRoleAgreggate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UserModel = ICR.Domain.Model.UserRoleAgreggate.User;

namespace ICR.API.Controllers
{
    [ApiController]
    [Route("api/churches")]
    [Authorize]
    [AuthorizeScope(UserModel.UserScope.FEDERATION)]
    public class ChurchController : ControllerBase
    {
        private readonly IChurchRepository _repository;

        public ChurchController(IChurchRepository repository)
        {
            _repository = repository;
        }

        // Anônimo: sem dados do ministro. Autenticado: resposta completa.
        private object ToPublic(ChurchResponseDto c) =>
            User.Identity?.IsAuthenticated == true
                ? c
                : new { c.Id, c.Name, c.Address, c.FederationId, c.FederationName };

        // GET: api/churches?pageNumber=1&pageQuantity=10
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> GetAll(
            [FromQuery(Name = "pageNumber")] int page = 1,
            [FromQuery(Name = "pageQuantity")] int pageQuantity = 50,
            [FromQuery(Name = "querySearch")] string? search = null)
        {
            var churches = await _repository.GetAllChurchesAsync(page, pageQuantity, search);
            return Ok(churches.Select(ToPublic));
        }

        // GET: api/churches/{id}
        // Liberado como a listagem: o usuário de igreja precisa ler o nome da própria igreja.
        [HttpGet("{id:long}")]
        [AllowAnonymous]
        public async Task<ActionResult<ChurchResponseDto>> GetById(long id)
        {
            var church = await _repository.GetByIdAsync(id);
            if (church == null)
                return NotFound();

            return Ok(ToPublic(church));
        }

        // GET: api/churches/federation/{federationId}
        [HttpGet("federation/{federationId:long}")]
        [AllowAnonymous]
        public async Task<IActionResult> GetByFederation(
            long federationId,
            [FromQuery(Name = "pageNumber")] int page = 1,
            [FromQuery(Name = "pageQuantity")] int pageQuantity = 50,
            [FromQuery(Name = "querySearch")] string? search = null)
        {
            var churches = await _repository.GetChurchesbyFederationId(
                federationId,
                page,
                pageQuantity,
                search);
            return Ok(churches.Select(ToPublic));
        }

        // POST: api/churches
        [HttpPost]
        public async Task<ActionResult<ChurchResponseDto>> Create([FromBody] ChurchDTO dto)
        {
            var church = await _repository.CreateAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = church.Id }, church);
        }

        // PATCH: api/churches/{id}
        [HttpPatch("{id:long}")]
        public async Task<ActionResult<ChurchResponseDto>> Update(long id, [FromBody] ChurchPatchDTO dto)
        {
            var updated = await _repository.UpdateAsync(id, dto);


            return Ok(updated);
        }

        // DELETE: api/churches/{id}
        // Desativa a Igreja em vez de deletar fisicamente
        [HttpDelete("{id:long}")]
        public async Task<IActionResult> Delete(long id)
        {
            var deactivated = await _repository.DeactivateAsync(id);


            return Ok(new { message = "Church deactivated successfully.", data = deactivated });
        }

    }
}
