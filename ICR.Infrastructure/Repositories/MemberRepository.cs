using ICR.Application.Services;
using ICR.Application.DTOs;
using ICR.Domain.Model;
using ICR.Domain.Model.FamilyAggregate;
using ICR.Domain.Model.MemberAggregate;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading.Tasks;

namespace ICR.Infra.Data.Repositories
{
    public class MemberRepository : IMemberRepository
    {
        private readonly ConnectionContext _context;

        public MemberRepository(ConnectionContext context)
        {
            _context = context;
        }

        public async Task<IEnumerable<MemberResponseDTO>> GetAllAsync(int page, int pageSize, string? search = null)
        {
            var query = _context.Members
                .Include(m => m.Family)
                    .ThenInclude(f => f!.Church)
                .Include(m => m.Family)
                    .ThenInclude(f => f!.Cell)
                .Include(m => m.Family)
                    .ThenInclude(f => f!.Man)
                .Include(m => m.Family)
                    .ThenInclude(f => f!.Woman)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(x => x.Name.ToLower().Contains(search.ToLower()));
            }

            var members = await query
                .OrderBy(m => m.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return members.Select(m => MapToResponse(m));
        }

        public async Task<MemberResponseDTO?> GetByIdAsync(long id)
        {
            var member = await _context.Members
                .Include(m => m.Family).ThenInclude(f => f!.Church)
                .Include(m => m.Family).ThenInclude(f => f!.Cell)
                .Include(m => m.Family).ThenInclude(f => f!.Man)
                .Include(m => m.Family).ThenInclude(f => f!.Woman)
                .FirstOrDefaultAsync(m => m.Id == id);

            return member == null ? null : MapToResponse(member);
        }

        public async Task<IEnumerable<MemberResponseDTO>> GetByFamilyAsync(long familyId, int page = 1, int pageSize = 50)
        {
            var members = await _context.Members
                .Include(m => m.Family).ThenInclude(f => f!.Church)
                .Include(m => m.Family).ThenInclude(f => f!.Cell)
                .Include(m => m.Family).ThenInclude(f => f!.Man)
                .Include(m => m.Family).ThenInclude(f => f!.Woman)
                .Where(m => m.FamilyId == familyId)
                .OrderBy(m => m.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return members.Select(m => MapToResponse(m));
        }

        public async Task<IEnumerable<MemberResponseDTO>> GetBirthdaysByMonthAsync(int monthNumber, long churchId, int page = 1, int pageSize = 50)
        {
            var members = await _context.Members
                .Include(m => m.Family).ThenInclude(f => f!.Church)
                .Include(m => m.Family).ThenInclude(f => f!.Cell)
                .Include(m => m.Family).ThenInclude(f => f!.Man)
                .Include(m => m.Family).ThenInclude(f => f!.Woman)
                .Where(m =>
                    m.Family!.ChurchId == churchId &&
                    m.BirthDate.Month == monthNumber
                )
                .OrderBy(m => m.BirthDate.Day).ThenBy(m => m.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return members
                .Select(m => MapToResponse(m))
                .ToList();
        }

        public async Task<IEnumerable<MemberResponseDTO>> GetFilteredAsync(
            long? federationId,
            long? churchId,
            long? cellId,
            int page,
            int pageSize,
            string? search = null)
        {
            var query = _context.Members
                .Include(m => m.Family).ThenInclude(f => f!.Church)
                .Include(m => m.Family).ThenInclude(f => f!.Cell)
                .Include(m => m.Family).ThenInclude(f => f!.Man)
                .Include(m => m.Family).ThenInclude(f => f!.Woman)
                .AsQueryable();

            query = ApplyScopeFilters(query, federationId, churchId, cellId);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var normalizedSearch = search.Trim().ToLower();
                query = query.Where(m => m.Name.ToLower().Contains(normalizedSearch));
            }

            var members = await query
                .OrderBy(m => m.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return members.Select(m => MapToResponse(m));
        }

        public async Task<IEnumerable<MemberClassCountDTO>> GetClassCountsAsync(long? federationId, long? churchId, long? cellId)
        {
            var query = _context.Members.AsNoTracking().AsQueryable();
            query = ApplyScopeFilters(query, federationId, churchId, cellId);

            return await query
                .GroupBy(m => m.Class)
                .Select(g => new MemberClassCountDTO
                {
                    Class = g.Key,
                    Total = g.Count()
                })
                .OrderBy(x => x.Class)
                .ToListAsync();
        }

        public async Task<IEnumerable<MemberRoleCountDTO>> GetRoleCountsAsync(long? federationId, long? churchId, long? cellId)
        {
            var query = _context.Members.AsNoTracking().AsQueryable();
            query = ApplyScopeFilters(query, federationId, churchId, cellId);

            return await query
                .GroupBy(m => m.Role)
                .Select(g => new MemberRoleCountDTO
                {
                    Role = g.Key,
                    Total = g.Count()
                })
                .OrderBy(x => x.Role)
                .ToListAsync();
        }

        public async Task<MemberResponseDTO> AddAsync(MemberDTO dto)
        {
            var family = await _context.Families
                .Include(f => f.Church)
                .Include(f => f.Cell)
                .FirstOrDefaultAsync(f => f.Id == dto.FamilyId);

            if (family == null)
            throw new BusinessRuleException($"A família de ID:{dto.FamilyId} não existe");

            Phone? phone = null;
            if (dto.CellPhone != null && 
                !string.IsNullOrWhiteSpace(dto.CellPhone.CountryCode) && 
                !string.IsNullOrWhiteSpace(dto.CellPhone.Number))
            {
                try
                {
                    phone = new Phone(dto.CellPhone.CountryCode, dto.CellPhone.Number);
                }
                catch (ArgumentException ex)
                {
                    throw new BusinessRuleException($"Telefone inválido: {ex.Message}");
                }
            }
            else if (dto.CellPhone != null && 
                     (string.IsNullOrWhiteSpace(dto.CellPhone.CountryCode) || 
                      string.IsNullOrWhiteSpace(dto.CellPhone.Number)))
            {
                // Se um dos campos foi preenchido, mas não ambos, ignore o telefone
                phone = null;
            }


            var calculatedClass = Member.ComputeClass(
                dto.Gender,
                dto.BirthDate,
                dto.HasBeenMarried
            );

            var member = new Member(
                dto.FamilyId,
                dto.Name,
                dto.Gender,
                dto.BirthDate,
                dto.HasBeenMarried,
                dto.Role,
                phone,
                calculatedClass
            );

            _context.Members.Add(member);
            await _context.SaveChangesAsync();

            var completeMember = await _context.Members
                    .Include(m => m.Family).ThenInclude(f => f!.Church)
                    .Include(m => m.Family).ThenInclude(f => f!.Cell)
                    .FirstOrDefaultAsync(m => m.Id == member.Id);

            return MapToResponse(completeMember!);
        }

        public async Task<MemberResponseDTO> UpdateAsync(long id, MemberPatchDTO dto)
        {
            var member = await _context.Members
                .Include(m => m.Family).ThenInclude(f => f!.Church)
                .Include(m => m.Family).ThenInclude(f => f!.Cell)
                .FirstOrDefaultAsync(m => m.Id == id);

            if (member == null)
            throw new NotFoundException($"O membro de ID:{id} não existe");

            var finalGender = dto.Gender ?? member.Gender;
            var finalBirthDate = dto.BirthDate ?? member.BirthDate;
            var finalHasBeenMarried =
                dto.HasBeenMarried == true || member.HasBeenMarried;

            bool affectsClass =
                dto.Gender.HasValue ||
                dto.BirthDate.HasValue ||
                dto.HasBeenMarried == true;

            if (dto.FamilyId.HasValue && dto.FamilyId.Value != member.FamilyId)
            {
                var family = await _context.Families
                    .Include(f => f.Church)
                    .Include(f => f.Cell)
                    .FirstOrDefaultAsync(f => f.Id == dto.FamilyId.Value);

                if (family == null)
                {
                    return new MemberResponseDTO { Id = member.Id };
                }

                member.SetFamily(dto.FamilyId.Value);
            }

            if (!string.IsNullOrWhiteSpace(dto.Name))
                member.SetName(dto.Name);

            if (dto.Gender.HasValue)
                member.SetGender(dto.Gender.Value);

            if (dto.BirthDate.HasValue)
                member.SetBirthDate(finalBirthDate);

            if (dto.HasBeenMarried == true && !member.HasBeenMarried)
                member.MarkAsMarried();

            if (dto.Role.HasValue)
                member.SetRole(dto.Role.Value);

            if (dto.CellPhone != null && !string.IsNullOrWhiteSpace(dto.CellPhone.CountryCode) && !string.IsNullOrWhiteSpace(dto.CellPhone.Number))
            {
                try
                {
                    var phone = new Phone(dto.CellPhone.CountryCode, dto.CellPhone.Number);
                    member.SetCellPhone(phone);
                }
                catch (ArgumentException ex)
                {
                    throw new BusinessRuleException($"Telefone inválido: {ex.Message}");
                }
            }
            else if (dto.CellPhone != null && 
                     (string.IsNullOrWhiteSpace(dto.CellPhone.CountryCode) || 
                      string.IsNullOrWhiteSpace(dto.CellPhone.Number)))
            {
                // Se um dos campos foi preenchido, mas não ambos, ignore o telefone
                // (não faz nada, mantém o telefone antigo ou nulo)
            }

            if (dto.Class.HasValue)
            {
                member.SetClass(dto.Class.Value);
            }
            else if (affectsClass)
            {
                var recalculatedClass = Member.ComputeClass(
                    finalGender,
                    finalBirthDate,
                    finalHasBeenMarried
                );

                member.SetClass(recalculatedClass);
            }

            await _context.SaveChangesAsync();

            return MapToResponse(member);
        }

        public async Task<MemberResponseDTO> RemoveAsync(long id)
        {
            var member = await _context.Members
                .Include(m => m.Family).ThenInclude(f => f!.Church)
                .Include(m => m.Family).ThenInclude(f => f!.Cell)
                .FirstOrDefaultAsync(m => m.Id == id);

            if (member == null)
            throw new NotFoundException($"O membro de ID:{id} não existe");

            _context.Members.Remove(member);
            await _context.SaveChangesAsync();

            return MapToResponse(member);
        }

        // ============================
        // Helper
        // ============================
        private static IQueryable<Member> ApplyScopeFilters(IQueryable<Member> query, long? federationId, long? churchId, long? cellId)
        {
            if (cellId.HasValue)
            {
                query = query.Where(m => m.Family != null && m.Family!.CellId == cellId.Value);
            }

            if (churchId.HasValue)
            {
                query = query.Where(m => m.Family != null && m.Family!.ChurchId == churchId.Value);
            }

            if (federationId.HasValue)
            {
                query = query.Where(m => m.Family != null && m.Family!.Church != null && m.Family!.Church.FederationId == federationId.Value);
            }

            return query;
        }

        private static MemberResponseDTO MapToResponse(Member m)
        {
            string? spouseName = null;

            if (m.HasBeenMarried && m.Family != null)
            {
                if (m.Gender == GenderType.HOMEM)
                {
                    spouseName = m.Family!.Woman?.Name;
                }
                else if (m.Gender == GenderType.MULHER)
                {
                    spouseName = m.Family!.Man?.Name;
                }
            }

            return new MemberResponseDTO
            {
                Id = m.Id,
                Name = m.Name,
                Role = m.Role,
                FamilyId = m.FamilyId,
                FamilyName = m.Family?.Name ?? "",
                FamilyChurchName = m.Family?.Church?.Name ?? "",
                FamilyCellName = m.Family?.Cell?.Name ?? "",
                BirthDate = m.BirthDate,
                HasBeenMarried = m.HasBeenMarried,
                SpouseName = spouseName,
                WeddingDate = m.Family?.WeddingDate,
                Gender = m.Gender,
                Class = m.Class,
                CellPhone = PhoneResponseDTO.FromEntity(m.CellPhone),
            };
        }
    }
}
