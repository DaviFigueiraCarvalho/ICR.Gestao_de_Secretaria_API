using System.Security.Cryptography;
using System.Text;
using ICR.Infra;
using Xunit;

namespace ICR.Tests.Integration
{
    public class MercadoPagoSignatureTests
    {
        private const string Secret = "segredo-de-teste";

        private static string Sign(string manifest) =>
            Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes(manifest))).ToLowerInvariant();

        [Fact]
        public void AssinaturaValida_Passa_EAdulterada_Falha()
        {
            var v1 = Sign("id:abc123;request-id:req-1;ts:1700000000;");
            var header = $"ts=1700000000,v1={v1}";

            Assert.True(MercadoPagoService.IsValidSignature(header, "req-1", "ABC123", Secret));
            Assert.False(MercadoPagoService.IsValidSignature(header, "req-1", "OUTRO", Secret));
            Assert.False(MercadoPagoService.IsValidSignature(header, "req-1", "ABC123", "segredo-errado"));
            Assert.False(MercadoPagoService.IsValidSignature(null, "req-1", "ABC123", Secret));
        }
    }
}
