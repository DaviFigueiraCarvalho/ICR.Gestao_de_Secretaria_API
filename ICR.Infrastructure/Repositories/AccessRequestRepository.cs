using ICR.Application.DTOs;
using ICR.Application.Services;
using ICR.Domain.Model.MemberAggregate;
using ICR.Domain.Model.UserRoleAgreggate;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ICR.Infra.Data.Repositories
{
    public class AccessRequestRepository
    {
        public const int MinimumSearchLength = 3;
        private const int MaximumCandidates = 8;
        private const int MinimumAge = 18;

        private readonly ConnectionContext _context;

        private readonly AccessRequestStore _store;

        public AccessRequestRepository(ConnectionContext context, AccessRequestStore store)
        {
            _context = context;
            _store = store;
        }

        // A busca é pública: só adultos sem usuário, poucos por vez e sem outros dados pessoais
        private IQueryable<Member> Eligible()
        {
            var bornUntil = DateOnly.FromDateTime(DateTime.Today).AddYears(-MinimumAge);
            return _context.Members.AsNoTracking()
                .Where(m => m.BirthDate <= bornUntil && !_context.Users.Any(u => u.MemberId == m.Id));
        }

        public async Task<List<AccessCandidateDTO>> SearchCandidatesAsync(string? name)
        {
            if ((name?.Trim().Length ?? 0) < MinimumSearchLength) return new();

            return await Eligible()
                .Search(name, term => m => DbSearch.Matches(m.Name, term))
                .OrderByRelevance(name, term => m => DbSearch.Rank(m.Name, term), m => m.Name)
                .Take(MaximumCandidates)
                .Select(m => new AccessCandidateDTO(m.Id, m.Name, m.Family!.Church.Name, m.Family.Cell.Name))
                .ToListAsync();
        }

        public async Task RequestAsync(long memberId, string? phone)
        {
            var digits = Digits(phone);
            if (digits.Length == 0)
                throw new BusinessRuleException("Informe o seu WhatsApp.");
            if (!await Eligible().AnyAsync(m => m.Id == memberId))
                throw new BusinessRuleException("Não é possível requisitar cadastro para este membro.");

            _store.Add(memberId, digits, null);
        }

        // nomes apenas, para o formulário de quem ainda não tem cadastro
        public async Task<List<ChurchOptionDTO>> GetChurchOptionsAsync()
        {
            var cells = await _context.Cells.AsNoTracking()
                .Select(c => new { c.Id, c.Name, c.ChurchId })
                .ToListAsync();
            var churches = await _context.Churches.AsNoTracking()
                .Where(c => c.IsActive)
                .OrderBy(c => c.Name)
                .Select(c => new { c.Id, c.Name })
                .ToListAsync();

            return churches.Select(church => new ChurchOptionDTO(church.Id, church.Name,
                cells.Where(c => c.ChurchId == church.Id).OrderBy(c => c.Name)
                    .Select(c => new CellOptionDTO(c.Id, c.Name)).ToList())).ToList();
        }

        public async Task RequestNewFamilyAsync(NewFamilyRequestDTO dto)
        {
            var requester = Clean(dto.Requester);
            var spouse = dto.Spouse == null ? null : Clean(dto.Spouse);

            if (dto.Gender is not (1 or 2))
                throw new BusinessRuleException("Informe o gênero.");
            if (requester.Phone == null)
                throw new BusinessRuleException("Informe o seu WhatsApp.");
            if (requester.BirthDate > DateOnly.FromDateTime(DateTime.Today).AddYears(-MinimumAge))
                throw new BusinessRuleException($"O cadastro é só para maiores de {MinimumAge} anos.");
            if (!await _context.Churches.AnyAsync(c => c.Id == dto.ChurchId && c.IsActive))
                throw new BusinessRuleException("Igreja inválida.");
            if (dto.CellId != null && !await _context.Cells.AnyAsync(c => c.Id == dto.CellId && c.ChurchId == dto.ChurchId))
                throw new BusinessRuleException("A célula não é dessa igreja.");

            _store.Add(null, requester.Phone, dto with { Requester = requester, Spouse = spouse });
        }

        private static NewPersonDTO Clean(NewPersonDTO? person)
        {
            var name = person?.Name?.Trim() ?? "";
            if (name.Length is < 3 or > 120 || !name.Any(char.IsLetter))
                throw new BusinessRuleException("Informe o nome completo.");
            if (person!.BirthDate.Year < 1900 || person.BirthDate > DateOnly.FromDateTime(DateTime.Today))
                throw new BusinessRuleException("Informe uma data de nascimento válida.");

            var phone = Digits(person.Phone);

            return new NewPersonDTO(name, person.BirthDate, phone.Length == 0 ? null : phone);
        }

        // DDD + número; vazio quando não informado
        private static string Digits(string? phone)
        {
            var digits = new string((phone ?? "").Where(char.IsDigit).ToArray());
            if (digits.Length is not (0 or 10 or 11))
                throw new BusinessRuleException("WhatsApp inválido: informe DDD e número.");
            return digits;
        }

        public async Task<List<AccessRequestDTO>> GetPendingAsync()
        {
            var pending = _store.All();
            var memberIds = pending.Where(r => r.MemberId != null).Select(r => r.MemberId!.Value).ToList();
            var members = await _context.Members.AsNoTracking()
                .Include(m => m.Family!).ThenInclude(f => f.Church)
                .Include(m => m.Family!).ThenInclude(f => f.Cell)
                .Where(m => memberIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id);
            var churches = await GetChurchOptionsAsync();
            var requests = new List<AccessRequestDTO>();

            foreach (var r in pending)
            {
                if (r.NewFamily is { } family)
                {
                    var church = churches.FirstOrDefault(c => c.Id == family.ChurchId);
                    requests.Add(new AccessRequestDTO(r.Id, null, family.Requester.Name, church?.Name ?? "",
                        church?.Cells.FirstOrDefault(c => c.Id == family.CellId)?.Name ?? "", r.CreatedAt, family, r.Phone, null));
                }
                // membro apagado depois do pedido: não há o que aprovar
                else if (members.TryGetValue(r.MemberId!.Value, out var member))
                {
                    requests.Add(new AccessRequestDTO(r.Id, member.Id, member.Name, member.Family?.Church?.Name ?? "",
                        member.Family?.Cell?.Name ?? "", r.CreatedAt, null, r.Phone, member.CellPhone?.E164Format));
                }
            }

            return requests;
        }

        public async Task<AccessCredentialsDTO?> ApproveAsync(long id, long? createdMemberId)
        {
            var request = _store.Find(id);
            if (request == null) return null;

            var memberId = request.MemberId ?? createdMemberId
                ?? throw new BusinessRuleException("Cadastre a família antes de aprovar este pedido.");
            var member = await _context.Members.FirstOrDefaultAsync(m => m.Id == memberId)
                ?? throw new BusinessRuleException($"Membro de ID:{memberId} não existe");
            if (await _context.Users.AnyAsync(u => u.MemberId == memberId))
                throw new BusinessRuleException("Este membro já tem usuário. Recuse o pedido.");

            var (baseName, password) = DefaultCredentials.For(member.Name, DateTime.Today.Year);
            var username = baseName;
            for (var n = 2; await _context.Users.AnyAsync(u => u.Username.ToLower() == username); n++)
                username = $"{baseName}{n}";

            // o índice único de users.MemberId barra duas aprovações simultâneas
            _context.Users.Add(new User(memberId, username,
                BCrypt.Net.BCrypt.HashPassword(password), User.UserScope.CHURCH));
            await _context.SaveChangesAsync();

            _store.Remove(id);
            _store.RemoveMember(memberId);

            return new AccessCredentialsDTO(username, password, member.Name, $"55{request.Phone}");
        }

        public bool Reject(long id) => _store.Remove(id);
    }
}
