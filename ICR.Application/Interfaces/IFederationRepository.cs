using ICR.Domain.Model.ChurchAggregate;
using ICR.Domain.Model.MemberAggregate;
using ICR.Application.DTOs;
using System.Collections.Generic;

namespace ICR.Application.Interfaces
{
    public interface IFederationRepository
    {
        Task<FederationResponseDTO> AddAsync(FederationDTO federation);
        Task<FederationResponseDTO?> GetByIdAsync(long id);
        Task<IEnumerable<FederationResponseDTO>> GetAllFederationsAsync(int page = 1, int pageSize = 50, string? search = null);
        Task<FederationResponseDTO> UpdateAsync(long id, FederationPatchDTO federation);
        Task<FederationResponseDTO> DeleteAsync(long id);

    }
}
