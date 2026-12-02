using System;

namespace ICR.Application.DTOs
{
    public class ReferenceDTO : System.ComponentModel.DataAnnotations.IValidatableObject
    {
        public DateTime CompetenceDate { get; set; }

        public IEnumerable<System.ComponentModel.DataAnnotations.ValidationResult> Validate(System.ComponentModel.DataAnnotations.ValidationContext context)
        {
            if (CompetenceDate == default)
                yield return new("CompetenceDate deve ser uma data válida", new[] { nameof(CompetenceDate) });
        }
    }

    public class ReferenceResponseDTO
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public DateTime CompetenceDate { get; set; }
        public DateTime CreatedAt { get; set; }
        public string ResultMessage { get; set; } = string.Empty;
    }
}
