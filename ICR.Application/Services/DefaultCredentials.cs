using System.Globalization;
using System.Linq;
using System.Text;

namespace ICR.Application.Services
{
    /// <summary>"Davi Figueira Carvalho", 2027 => davi_carvalho / Davi@2027</summary>
    public static class DefaultCredentials
    {
        public static (string Username, string Password) For(string name, int year)
        {
            // sem acento nem pontuação: a pessoa precisa conseguir digitar em qualquer teclado
            var plain = new string(name.Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                .Where(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c))
                .ToArray()).ToLowerInvariant();

            var words = plain.Split((char[]?)null, System.StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                throw new System.ArgumentException("Nome do membro não permite gerar usuário.");

            var first = words[0];
            var username = words.Length > 1 ? $"{first}_{words[^1]}" : first;
            return (username, $"{char.ToUpperInvariant(first[0])}{first[1..]}@{year}");
        }
    }
}
