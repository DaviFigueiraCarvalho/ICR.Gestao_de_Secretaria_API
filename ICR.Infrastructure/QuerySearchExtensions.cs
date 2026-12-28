using System.Linq.Expressions;

namespace ICR.Infra
{
    public static class QuerySearchExtensions
    {
        /// <summary>Aplica o filtro de busca só quando há termo, já sem espaços nas pontas.</summary>
        public static IQueryable<T> Search<T>(this IQueryable<T> query, string? search,
            Func<string, Expression<Func<T, bool>>> predicate) =>
            string.IsNullOrWhiteSpace(search) ? query : query.Where(predicate(search.Trim()));
    }
}
