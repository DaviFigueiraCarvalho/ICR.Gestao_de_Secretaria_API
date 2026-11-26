using Microsoft.AspNetCore.Authorization;
using ICR.Domain.DTOs;
using ICR.Domain.Model.FamilyAggregate;
using Microsoft.AspNetCore.Mvc;
using System.Threading.Tasks;

namespace ICR.API.Controllers
{
    [ApiController]
    [Route("api/families")]
    [Authorize]
    public class FamilyController : ControllerBase
    {
        private readonly IFamilyRepository _repository;

        public FamilyController(IFamilyRepository familyRepository)
        {
            _repository = familyRepository;
        }

        // GET api/families?pageNumber=1&pageQuantity=10
        [HttpGet]
        public async Task<IActionResult> Get(
            [FromQuery(Name = "pageNumber")] int page = 1,
            [FromQuery(Name = "pageQuantity")] int pageQuantity = 50,
            [FromQuery(Name = "querySearch")] string? search = null)
        {
            if (page < 1) page = 1;
            if (pageQuantity < 1) pageQuantity = 50;

            var families = await _repository.GetAsync(page, pageQuantity, search);
            return Ok(families);
        }

        // GET api/families/5
        [HttpGet("{id:long}")]
        public async Task<IActionResult> GetById(long id)
        {
            var family = await _repository.GetByIdAsync(id);

            if (family == null)
                return NotFound(new { message = "Family not found" });

            return Ok(family);
        }

        // GET api/families/filter?churchId=10&federationId=2&cellId=5&pageNumber=1&pageQuantity=50&querySearch=silva
        [HttpGet("filter")]
        public async Task<IActionResult> GetFiltered(
            [FromQuery] long? churchId,
            [FromQuery] long? federationId,
            [FromQuery] long? cellId,
            [FromQuery(Name = "pageNumber")] int page = 1,
            [FromQuery(Name = "pageQuantity")] int pageQuantity = 50,
            [FromQuery(Name = "querySearch")] string? search = null)
        {
            if (page < 1) page = 1;
            if (pageQuantity < 1) pageQuantity = 50;

            var families = await _repository.GetFilteredAsync(
                churchId,
                cellId,
                page,
                pageQuantity,
                search,
                federationId);
            return Ok(families);
        }

        // GET api/families/wedding/month/6
        [HttpGet("wedding/month/{month:int}")]
        public async Task<IActionResult> GetByWeddingMonth(
            int month,
            [FromQuery(Name = "pageNumber")] int page = 1,
            [FromQuery(Name = "pageQuantity")] int pageQuantity = 50)
        {
            if (page < 1) page = 1;
            if (pageQuantity < 1) pageQuantity = 50;

            if (month < 1 || month > 12)
                return BadRequest(new { message = "Invalid month" });

            var families = await _repository
                .GetFamiliesByWeddingBirthdayMonthAsync(month, page, pageQuantity);

            return Ok(families);
        }

        // POST api/families
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] FamilyDTO dto)
        {
            var result = await _repository.AddAsync(dto);

            if (result.Id == 0)
                return BadRequest(result);

            return Ok(result);
        }

        // PATCH api/families/5
        [HttpPatch("{id:long}")]
        public async Task<IActionResult> Update(long id, [FromBody] FamilyPatchDTO dto)
        {
            var updated = await _repository.UpdateAsync(id, dto);

            if (updated == null)
                return NotFound();

            return Ok(updated);
        }

        // DELETE api/families/5
        [HttpDelete("{id:long}")]
        public async Task<IActionResult> Delete(long id)
        {
            var result = await _repository.DeleteAsync(id);

            if (result.Id == 0)
                return NotFound(result);

            return Ok(result);
        }
    }
}
