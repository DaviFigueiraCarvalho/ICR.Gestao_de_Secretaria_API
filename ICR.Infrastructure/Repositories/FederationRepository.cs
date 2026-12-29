using ICR.Application.Services;
using ICR.Application.DTOs;
using ICR.Domain.Model.ChurchAggregate;
using ICR.Domain.Model.FederationAggregate;
using ICR.Domain.Model.MinisterAggregate;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ICR.Infra.Repositories
{
    public class FederationRepository : IFederationRepository
    {
        private readonly ConnectionContext _context;

        public FederationRepository(ConnectionContext context)
        {
            _context = context;
        }

        

        // CREATE
        public async Task<FederationResponseDTO> AddAsync(FederationDTO dto)
        {
            Minister? minister = null;

            if (dto.MinisterId.HasValue && dto.MinisterId.Value > 0)
            {
                minister = await _context.Ministers
                    .FirstOrDefaultAsync(m => m.Id == dto.MinisterId.Value);

                if (minister == null)
                    throw new BusinessRuleException($"O pastor de ID:{dto.MinisterId} não existe");
            }
            if(dto.MinisterId==0)
            {
                dto.MinisterId = null;
            }


            var federation = new Federation(dto.Name, dto.MinisterId, dto.Type);

            await _context.Federations.AddAsync(federation);
            await _context.SaveChangesAsync();

            return new FederationResponseDTO
            {
                Id = federation.Id,
                Name = federation.Name,
                Type = federation.Type,
                MinisterId = federation.MinisterId,
                ResultMessage = "Federação criada com sucesso."
            };
        }

        // READ DTO
        public async Task<FederationResponseDTO?> GetByIdAsync(long id)
        {
            var federation = await _context.Federations
                            .FirstOrDefaultAsync(f => f.Id == id);

            if (federation == null)
                return null;

            return await _context.Federations
                .Include(f => f.Minister)
                .Where(f => f.Id == id)
                .Select(f => new FederationResponseDTO
                {
                    Id = f.Id,
                    Name = f.Name,
                    Type = f.Type,
                    MinisterId = f.MinisterId,
                    MinisterName = f.Minister != null ? f.Minister!.Member!.Name : null
                })
                .FirstOrDefaultAsync();
        }

        public async Task<IEnumerable<FederationResponseDTO>> GetAllFederationsAsync(int page = 1, int pageSize = 50, string? search = null)
        {
            var query = _context.Federations
                .Include(f => f.Minister)
                .AsQueryable();

            query = query.Search(search, term => f => DbSearch.Matches(f.Name, term));

            return await query
                .OrderByRelevance(search, term => f => DbSearch.Rank(f.Name, term), f => f.Name)
                .ThenBy(f => f.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(f => new FederationResponseDTO
                {
                    Id = f.Id,
                    Name = f.Name,
                    Type = f.Type,
                    MinisterId = f.MinisterId,
                    MinisterName = f.Minister != null ? f.Minister!.Member!.Name : null
                })
                .ToListAsync();
        }

        // UPDATE usando métodos da entidade
        public async Task<FederationResponseDTO> UpdateAsync(long id, FederationPatchDTO dto)
        {
            var federation = await _context.Federations
                .FirstOrDefaultAsync(f => f.Id == id);

            if (federation == null)
            throw new NotFoundException($"Federação de ID:{id} não encontrada.");

            string? ministerName = null;

            // PATCH de MinisterId
            if (dto.MinisterId.HasValue)
            {
                if (dto.MinisterId.Value == 0)
                {
                    // remove ministro
                    federation.SetMinisterId(null);
                }
                else
                {
                    var minister = await _context.Ministers
                        .Include(m => m.Member)
                        .FirstOrDefaultAsync(m => m.Id == dto.MinisterId.Value);

                    if (minister == null)
                    throw new BusinessRuleException($"O pastor/presbítero de ID:{dto.MinisterId.Value} não existe");

                    federation.SetMinisterId(minister.Id);
                    ministerName = minister.Member!.Name;
                }
            }

            // PATCH de Name
            if (!string.IsNullOrWhiteSpace(dto.Name))
            {
                federation.SetName(dto.Name);
            }

            if (dto.Type.HasValue)
            {
                federation.Type = dto.Type.Value;
            }

            await SaveAsync();

            return new FederationResponseDTO
            {
                Id = federation.Id,
                Name = federation.Name,
                Type = federation.Type,
                MinisterId = federation.MinisterId,
                MinisterName = ministerName,
                ResultMessage = $"Federação {federation.Name} atualizada com sucesso."
            };
        }


        // DELETE
        public async Task<FederationResponseDTO> DeleteAsync(long id)
        {
            var federation = await _context.Federations
                .FirstOrDefaultAsync(c => c.Id == id); ;
            if (federation == null)
                throw new NotFoundException($"Federação de ID:{id} não encontrada.");

            _context.Federations.Remove(federation);
            await SaveAsync();
            return new FederationResponseDTO
            {
                ResultMessage = $"Federação {federation.Name}, deletada com sucesso."
            };
        }

        // Salva alterações no banco
        public async Task SaveAsync()
        {
            await _context.SaveChangesAsync();
        }
    }
}
