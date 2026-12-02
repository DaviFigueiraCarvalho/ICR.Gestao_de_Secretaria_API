using ICR.Domain.Model.RepassAggregate;
using ICR.Application.DTOs;
using System.Collections.Generic;

namespace ICR.Application.Interfaces
{
    public interface IRepassRepository
    {
        Task<RepassResponseDTO> AddAsync(RepassDTO repass);
        Task<RepassResponseDTO?> GetByIdAsync(long id);
        Task<IEnumerable<RepassResponseDTO>> GetAllAsync(int pageNumber, int pageQuantity, string? search = null);
        Task<IEnumerable<RepassResponseDTO>> GetByChurchIdAsync(long churchId, int page = 1, int pageSize = 50);
        Task<IEnumerable<RepassResponseDTO>> GetByReferenceIdAsync(long reference, int page = 1, int pageSize = 50);
        Task<RepassSummaryDTO> GetSummaryByReferenceIdAsync(long referenceId);
        Task<RepassResponseDTO> UpdateAsync(long id, RepassUpdateDTO dto);
        Task<RepassResponseDTO> DeleteAsync(long id);
        Task<Reference?> GetReferenceByIdAsync(long id);
        Task<IEnumerable<Reference>> GetAllReferencesAsync(int page = 1, int pageSize = 50);
        Task<ReferenceResponseDTO> CreateReferenceAsync(ReferenceDTO dto);
    }
}
