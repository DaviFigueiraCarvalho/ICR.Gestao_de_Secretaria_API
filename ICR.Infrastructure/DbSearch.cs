using System.Globalization;
using System.Text;

namespace ICR.Infra
{
    /// <summary>
    /// Busca textual sem acento e tolerante a erro de digitação.
    /// No PostgreSQL vira a função icr_search (migration AddTrigramSearch), que usa os índices pg_trgm.
    /// </summary>
    public static class DbSearch
    {
        // O corpo só roda no banco InMemory dos testes: ignora acento e caixa, sem tolerância a erro.
        public static bool Matches(string? text, string term) =>
            text != null && Normalize(text).Contains(Normalize(term));

        private static string Normalize(string value) =>
            string.Concat(value.Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
                .ToLowerInvariant();
    }
}
