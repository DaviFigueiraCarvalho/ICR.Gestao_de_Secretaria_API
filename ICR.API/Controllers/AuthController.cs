using ICR.Application.Services;
using ICR.Application.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ICR.API.Controllers
{
    [ApiController]
    [Route("api/v1/auth")]
    public class AuthController : ControllerBase
    {
        private readonly AuthService _authService;

        public AuthController(AuthService authService) => _authService = authService;

        [HttpPost("login")]
        [EnableRateLimiting("Login")]
        public async Task<IActionResult> Login([FromBody] AuthRequestDTO dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Username) || string.IsNullOrWhiteSpace(dto.Password))
                return BadRequest("Username e senha são obrigatórios");

            var result = await _authService.LoginAsync(dto.Username, dto.Password, dto.RememberMe);

            return result == null ? Unauthorized("Usuário ou senha inválidos") : Ok(result);
        }

        // Renova a sessão (2h) a partir do refresh token do "lembre de mim"
        [HttpPost("refresh")]
        [EnableRateLimiting("Login")]
        public async Task<IActionResult> Refresh([FromBody] RefreshRequestDTO dto)
        {
            var result = string.IsNullOrWhiteSpace(dto.RefreshToken) ? null : await _authService.RefreshAsync(dto.RefreshToken);
            return result == null ? Unauthorized("Sessão inválida ou expirada") : Ok(result);
        }
    }
}
