using ICR.Application.DTOs;
using ICR.Infra;
using Xunit;

namespace ICR.Tests.Integration
{
    public class CalculadoraTests
    {
        [Fact]
        public void Calcula_como_a_planilha()
        {
            // arrec 10000, custos 3000, reserva 2000 -> saldo 5000, 15% = 1500
            var (reserva, repasse) = CalculadoraService.Calcular(new CalculadoraRepasseDTO { Arrecadacao = 10000, Aluguel = 3000 });
            Assert.Equal(2000m, reserva);
            Assert.Equal(1500m, repasse);
            // saldo negativo -> mínimo de 150
            Assert.Equal(150m, CalculadoraService.Calcular(new CalculadoraRepasseDTO { Arrecadacao = 1000, Aluguel = 5000 }).Repasse);
            // taxa: líquido após 4.98% >= 1500
            var bruto = CalculadoraService.Bruto(1500m, 4.98m);
            Assert.True(bruto * (1 - 0.0498m) >= 1500m);
        }
    }
}
