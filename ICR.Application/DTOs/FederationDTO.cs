using System;

namespace ICR.Application.DTOs
{
    public class FederationDTO
    { 
        public string Name { get; set; } = string.Empty;      // Nome da comissão
        public long? MinisterId { get; set; }
        public required ICR.Domain.Model.FederationAggregate.FederationType Type { get; set; }

    }

    public class FederationResponseDTO
    {
        public long Id { get; set; }          // Identificador único da comissão
        public string Name { get; set; } = string.Empty;      // Nome da comissão
        public ICR.Domain.Model.FederationAggregate.FederationType Type { get; set; }
        public long? MinisterId { get; set; }
        public string? MinisterName { get; set; }
        public string ResultMessage { get; set; } = string.Empty;
    }
    public class FederationPatchDTO
    {
        public string? Name { get; set; }      // Nome da comissão
        public long? MinisterId { get; set; }
        public ICR.Domain.Model.FederationAggregate.FederationType? Type { get; set; }

    }

}
