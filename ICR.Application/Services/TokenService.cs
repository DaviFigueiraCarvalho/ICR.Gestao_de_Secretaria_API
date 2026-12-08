using ICR.Domain.Model.FederationAggregate;
using ICR.Domain.Model.UserRoleAgreggate;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace ICR.Application.Services
{
    public class TokenService
    {
        private readonly IConfiguration _configuration;

        // IConfiguration será injetado pelo projeto API
        public TokenService(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        // Sessão (access token) sempre 2h; "lembre de mim" emite um refresh token de 30 dias
        public static readonly TimeSpan AccessLifetime = TimeSpan.FromHours(2);
        public static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(30);
        public const string AccessAudience = "access";
        public const string RefreshAudience = "refresh";

        private SymmetricSecurityKey Key()
        {
            var secret = _configuration["JWT_KEY"];
            if (string.IsNullOrEmpty(secret))
                throw new InvalidOperationException("JWT secret not configured.");
            return new SymmetricSecurityKey(Encoding.ASCII.GetBytes(secret));
        }

        private string Write(IEnumerable<Claim> claims, string audience, TimeSpan lifetime)
        {
            var handler = new JwtSecurityTokenHandler();
            return handler.WriteToken(handler.CreateToken(new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(claims),
                Audience = audience,
                Expires = DateTime.UtcNow.Add(lifetime),
                SigningCredentials = new SigningCredentials(Key(), SecurityAlgorithms.HmacSha256Signature)
            }));
        }

        public string GenerateToken(User user)
        {
            if (user == null) throw new ArgumentNullException(nameof(user));
            // JWT_ACCESS_MINUTES só existe para testar a expiração; o padrão é 2h
            var lifetime = int.TryParse(_configuration["JWT_ACCESS_MINUTES"], out var min) && min > 0
                ? TimeSpan.FromMinutes(min) : AccessLifetime;
            return Write(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.Username),
                new Claim(ClaimTypes.Role, user.Scope.ToString()),
                new Claim("scope", user.Scope.ToString())
            }, AccessAudience, lifetime);
        }

        public string GenerateRefreshToken(User user) =>
            Write(new[] { new Claim(ClaimTypes.Name, user.Username) }, RefreshAudience, RefreshLifetime);

        /// <summary>Username do refresh token válido, ou null.</summary>
        public string? ValidateRefreshToken(string refreshToken)
        {
            try
            {
                var principal = new JwtSecurityTokenHandler().ValidateToken(refreshToken, new TokenValidationParameters
                {
                    IssuerSigningKey = Key(),
                    ValidateIssuerSigningKey = true,
                    ValidateIssuer = false,
                    ValidateAudience = true,
                    ValidAudience = RefreshAudience,
                    ValidateLifetime = true
                }, out _);
                return principal.FindFirst(ClaimTypes.Name)?.Value;
            }
            catch (Exception) { return null; }
        }
    }
}
