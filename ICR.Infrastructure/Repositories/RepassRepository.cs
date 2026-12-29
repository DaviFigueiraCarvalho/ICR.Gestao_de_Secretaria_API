using ICR.Application.DTOs;
using ICR.Domain.Model.RepassAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Internal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ICR.Infra.Repositories
{
    public class RepassRepository : IRepassRepository
    {
        private readonly ConnectionContext _context;

        public RepassRepository(ConnectionContext context)
        {
            _context = context;
        }

        public async Task<RepassResponseDTO> AddAsync(RepassDTO dto)
        {
            var church = await _context.Churches
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == dto.ChurchId);
            var reference = await _context.References
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == dto.Reference);
            if (church == null)
                throw new BusinessRuleException($"A igreja de ID:{dto.ChurchId} não existe");

            if (reference == null)
                throw new BusinessRuleException($"A referência de ID:{dto.Reference} não existe");

            var repass = new Repass(
                churchId: dto.ChurchId,
                reference: dto.Reference,
                amount: dto.Amount
            );

            _context.Repasses.Add(repass);
            await _context.SaveChangesAsync();

            return new RepassResponseDTO
            {
                Id = repass.Id,
                ChurchId = repass.ChurchId,
                Reference = repass.ReferenceId,
                ReferenceName = reference.Name,
                Amount = repass.Amount
            };
        }

        public async Task<RepassResponseDTO?> GetByIdAsync(long id)
        {
            var repass = await _context.Repasses
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == id);
            var reference = await _context.References
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == id);

            if (repass == null)
                return null;

            return new RepassResponseDTO
            {
                Id = repass.Id,
                ChurchId = repass.ChurchId,
                Reference = repass.ReferenceId,
                Amount = repass.Amount
            };
        }

        public async Task<IEnumerable<RepassResponseDTO>> GetAllAsync(int pageNumber, int pageQuantity, string? search = null)
        {
            var query = _context.Repasses
                .AsNoTracking()
                .Include(r => r.Church)
                .AsQueryable();

            query = query.Search(search, term => r => DbSearch.Matches(r.Church!.Name, term));

            return await query
                .OrderByRelevance(search, term => r => DbSearch.Rank(r.Church!.Name, term), r => r.Church!.Name)
                .ThenBy(r => r.Id)
                .Skip((pageNumber - 1) * pageQuantity)
                .Take(pageQuantity)
                .Select(r => new RepassResponseDTO
                {
                    Id = r.Id,
                    ChurchId = r.ChurchId,
                    ChurchName = r.Church!.Name,
                    Reference = r.ReferenceId,
                    Amount = r.Amount
                })
                .ToListAsync();
        }

        public async Task<IEnumerable<RepassResponseDTO>> GetByChurchIdAsync(long churchId, int page = 1, int pageSize = 50)
        {
            return await _context.Repasses
               .AsNoTracking()
               .Include(r => r.Church)
               .Where(r => r.ChurchId == churchId)
               .OrderBy(r => r.Id)
               .Skip((page - 1) * pageSize)
                .Take(pageSize)
               .Select(r => new RepassResponseDTO
               {
                   Id = r.Id,
                   ChurchId = r.ChurchId,
                   ChurchName = r.Church!.Name,
                   Reference = r.ReferenceId,
                   Amount = r.Amount
               })
               .ToListAsync();
        }

        public async Task<IEnumerable<RepassResponseDTO>> GetByReferenceIdAsync(long reference, int page = 1, int pageSize = 50)
        {
            return await _context.Repasses
                .AsNoTracking()
                .Include(r => r.Church)
                .Where(r => r.ReferenceId == reference)
                .OrderBy(r => r.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(r => new RepassResponseDTO
                {
                    Id = r.Id,
                    ChurchId = r.ChurchId,
                    ChurchName = r.Church!.Name,
                    FederationName = r.Church!.Federation!.Name,
                    Reference = r.ReferenceId,
                    Amount = r.Amount
                })
                .ToListAsync();
        }

        public async Task<RepassSummaryDTO> GetSummaryByReferenceIdAsync(long referenceId)
        {
            var activeChurchesCount = await _context.Churches
                .AsNoTracking()
                .CountAsync(church => church.IsActive);

            // Há no máximo um repasse por igreja/referência no fluxo da tela. O
            // agrupamento mantém o resumo correto mesmo se houver dados legados
            // duplicados, considerando a maior contribuição da igreja.
            var repassesByChurch = await _context.Repasses
                .AsNoTracking()
                .Where(repass => repass.ReferenceId == referenceId)
                .GroupBy(repass => repass.ChurchId)
                .Select(group => new
                {
                    Amount = group.Max(repass => repass.Amount),
                    IsActive = group.Max(repass => repass.Church!.IsActive ? 1 : 0) == 1
                })
                .ToListAsync();

            // Igrejas desativadas contam como repassadas se pagaram na referência,
            // mas nunca entram nas pendentes.
            var churchesUpToDate = repassesByChurch.Count(repass => repass.Amount > 0);
            var activeUpToDate = repassesByChurch.Count(repass => repass.Amount > 0 && repass.IsActive);

            return new RepassSummaryDTO
            {
                ReferenceId = referenceId,
                ChurchesUpToDate = churchesUpToDate,
                PendingChurches = Math.Max(0, activeChurchesCount - activeUpToDate),
                TotalRepassed = repassesByChurch.Sum(repass => repass.Amount),
            };
        }

        public async Task<RepassResponseDTO> UpdateAsync(long id, RepassUpdateDTO dto)
        {
            var repass = await _context.Repasses
                .FirstOrDefaultAsync(r => r.Id == id);

            if (repass == null)
            throw new NotFoundException($"o repasse de ID:{id} não existe");

            // ChurchId só atualiza se vier e se existir
            if (dto.ChurchId.HasValue)
            {
                var churchExists = await _context.Churches
                    .AnyAsync(c => c.Id == dto.ChurchId.Value);

                if (!churchExists)
                throw new BusinessRuleException($"a church de ID:{dto.ChurchId.Value} não existe");

                repass.SetChurchId(dto.ChurchId.Value);
            }

            // Reference opcional
            if (dto.Reference!.HasValue)
                repass.SetReference(dto.Reference!.Value);

            // Amount opcional
            if (dto.Amount.HasValue)
                repass.SetAmount(dto.Amount.Value);

            await _context.SaveChangesAsync();

            return new RepassResponseDTO
            {
                Id = repass.Id,
                ChurchId = repass.ChurchId,
                Reference = repass.ReferenceId,
                Amount = repass.Amount
            };
        }


        public async Task<RepassResponseDTO> DeleteAsync(long id)
        {
            var repass = await _context.Repasses
                .FirstOrDefaultAsync(r => r.Id == id);

            if (repass == null)
                throw new NotFoundException($"O repasse de ID:{id} não existe");

            _context.Repasses.Remove(repass);
            await _context.SaveChangesAsync();

            return new RepassResponseDTO
            {
                Id = repass.Id,
                ChurchId = repass.ChurchId,
                Reference = repass.ReferenceId,
                Amount = repass.Amount
            };
        }


        public async Task<Reference?> GetReferenceByIdAsync(long id)
        {
            // Busca a referência pelo ID, sem tracking porque não vamos alterar nada, óbvio
            return await _context.References
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == id);
        }

        public async Task<IEnumerable<Reference>> GetAllReferencesAsync(int page = 1, int pageSize = 50)
        {
            // Retorna tudo, simples, direto, sem frescura
            return await _context.References
                .AsNoTracking()
                .OrderBy(r => r.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();
        }

        public async Task<ReferenceResponseDTO> CreateReferenceAsync(ReferenceDTO dto)
        {
            // Validar se a reference já existe para esta data de competência
            var existingReference = await _context.References
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.CompetenceDate.Date == dto.CompetenceDate.Date);

            if (existingReference != null)
            throw new BusinessRuleException($"Já existe uma referência para {dto.CompetenceDate:MMMM/yyyy}");

            var reference = new Reference(dto.CompetenceDate);
            _context.References.Add(reference);
            await _context.SaveChangesAsync();

            return new ReferenceResponseDTO
            {
                Id = reference.Id,
                Name = reference.Name,
                CompetenceDate = reference.CompetenceDate,
                CreatedAt = reference.CreatedAt
            };
        }

    }
}
