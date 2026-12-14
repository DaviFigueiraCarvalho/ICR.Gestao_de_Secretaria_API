using ICR.API.Authorization;
using ICR.Domain.Model.FederationAggregate;
using ICR.Domain.Model.UserRoleAgreggate;
using ICR.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UserModel = ICR.Domain.Model.UserRoleAgreggate.User;

namespace ICR.API.Controllers
{
    [ApiController]
    [Route("api/federations")]
    [Authorize]
    [AuthorizeScope(UserModel.UserScope.NATIONAL)]
    public class FederationController : ControllerBase
    {
        private readonly IFederationRepository _repository;

        public FederationController(IFederationRepository repository)
        {
            _repository = repository;
        }

        // POST: api/federations
        [HttpPost]
        public async Task<ActionResult<IEnumerable<Federation>>> Create([FromBody] FederationDTO dto)
        {
            var result = await _repository.AddAsync(dto);
            return Ok(result);
        }

        // GET: api/federations
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> GetAll(
            [FromQuery(Name = "pageNumber")] int page = 1,
            [FromQuery(Name = "pageQuantity")] int pageQuantity = 50,
            [FromQuery] string? search = null)
        {
            var federations = await _repository.GetAllFederationsAsync(page, pageQuantity, search);
            // Anônimo: só id/nome. Autenticado: inclui tipo e ministro.
            if (User.Identity?.IsAuthenticated == true) return Ok(federations);
            return Ok(federations.Select(f => new { f.Id, f.Name }));
        }

        // GET: api/federations/{id}
        [HttpGet("{id:long}")]
        public async Task<ActionResult<FederationResponseDTO>> GetById(long id)
        {
            var federation = await _repository.GetByIdAsync(id);

            if (federation == null)
                return NotFound();

            return Ok(federation);
        }

        // PATCH: api/federations/{id}
        [HttpPatch("{id:long}")]
        public async Task<IActionResult> Patch(long id, [FromBody] FederationPatchDTO dto)
        {
            var updated = await _repository.UpdateAsync(id, dto);

            if (updated==null)
                return NotFound();

            return NoContent();
        }




        // DELETE: api/federations/{id}
        [HttpDelete("{id:long}")]
        public async Task<IActionResult> Delete(long id)
        {
            var deleted = await _repository.DeleteAsync(id);


            return NoContent();
        }
    }
}
