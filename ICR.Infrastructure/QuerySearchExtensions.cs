using System.Linq.Expressions;

namespace ICR.Infra
{
    public static class QuerySearchExtensions
    {
        /// <summary>
        /// Exige cada palavra do termo, em qualquer ordem. Comparar a frase inteira deixava
        /// "davi souza" trazer "Maria da Souza".
        /// </summary>
        public static IQueryable<T> Search<T>(this IQueryable<T> query, string? search,
            Func<string, Expression<Func<T, bool>>> predicate)
        {
            var words = search?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
            return words.Aggregate(query, (filtered, word) => filtered.Where(predicate(word)));
        }

        /// <summary>
        /// Com termo: mais relevante primeiro, empate em ordem alfabética. Sem termo não ordena nada,
        /// e o ThenBy de quem chama decide.
        /// </summary>
        public static IOrderedQueryable<T> OrderByRelevance<T>(this IQueryable<T> query, string? search,
            Func<string, Expression<Func<T, double>>> rank, Expression<Func<T, string?>> name)
        {
            var term = string.Join(' ', search?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>());
            return term.Length == 0
                ? query.OrderBy(_ => 0)
                : query.OrderByDescending(rank(term)).ThenBy(name);
        }
    }
}
