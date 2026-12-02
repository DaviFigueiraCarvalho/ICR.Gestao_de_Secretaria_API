using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace ICR.Tests.Integration
{
    public class DomainExceptionTests : BaseIntegrationTest
    {
        public DomainExceptionTests(CustomWebApplicationFactory factory) : base(factory) { }

        [Fact]
        public async Task Delete_CelulaInexistente_DeveRetornar404ComMensagem()
        {
            await LoginAndAuthenticateAsync("admin", "Password123!");

            var response = await _client.DeleteAsync("/api/cells/99999");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Contains("99999", await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task Post_CelulaComIgrejaInexistente_DeveRetornar400()
        {
            await LoginAndAuthenticateAsync("admin", "Password123!");

            var response = await _client.PostAsJsonAsync("/api/cells", new { Name = "X", ChurchId = 99999, Type = 0 });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task Patch_FederacaoInexistente_DeveRetornar404()
        {
            await LoginAndAuthenticateAsync("admin", "Password123!");

            var response = await _client.PatchAsJsonAsync("/api/federations/99999", new { Name = "Y" });

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }
}
