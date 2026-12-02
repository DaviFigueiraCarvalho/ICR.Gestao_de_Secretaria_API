using ICR.Application.Interfaces;
using ICR.Application.DTOs;
using ICR.Domain.Model.UserRoleAgreggate;

namespace ICR.Application.Services
{
    public class AuthService
    {
        private readonly IUserRoleRepository _users;
        private readonly TokenService _tokens;

        public AuthService(IUserRoleRepository users, TokenService tokens)
        {
            _users = users;
            _tokens = tokens;
        }

        /// <summary>Retorna null quando usuário ou senha são inválidos.</summary>
        public async Task<AuthResponseDTO?> LoginAsync(string username, string password)
        {
            var user = await _users.GetUserEntityByUsernameAsync(username);

            if (user == null || !BCrypt.Net.BCrypt.Verify(password, user.PasswordHash))
                return null;

            return new AuthResponseDTO
            {
                Id = user.Id,
                Username = user.Username,
                Scope = user.Scope,
                MemberId = user.MemberId,
                ChurchId = user.Member?.Family?.ChurchId,
                FederationId = user.Member?.Family?.Church?.FederationId,
                MemberName = user.Member?.Name,
                Token = $"Bearer {_tokens.GenerateToken(user)}"
            };
        }
    }
}
