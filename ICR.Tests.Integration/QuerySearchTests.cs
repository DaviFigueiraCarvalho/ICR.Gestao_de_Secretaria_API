using System.Linq;
using ICR.Infra;

namespace ICR.Tests.Integration
{
    public class QuerySearchTests
    {
        [Theory]
        [InlineData("davi souza", new[] { "Davi Fadlallah Tristão de Souza" })]
        [InlineData("  SOUZA  davi ", new[] { "Davi Fadlallah Tristão de Souza" })]
        [InlineData("", new[] { "Davi Fadlallah Tristão de Souza", "Maria da Souza" })]
        public void Search_RequiresEveryWord(string term, string[] expected)
        {
            var names = new[] { "Davi Fadlallah Tristão de Souza", "Maria da Souza" }.AsQueryable();

            var found = names.Search(term, word => name => DbSearch.Matches(name, word));

            Assert.Equal(expected, found.ToArray());
        }

        [Fact]
        public void OrderByRelevance_PutsTheClosestNameFirst()
        {
            var names = new[] { "Maria Davila", "David Lima", "José Davi", "Davi Souza", "Davi" }.AsQueryable();

            var ordered = names.OrderByRelevance("davi", term => name => DbSearch.Rank(name, term), name => name);

            Assert.Equal(new[] { "Davi", "Davi Souza", "José Davi", "David Lima", "Maria Davila" }, ordered.ToArray());
        }
    }
}
