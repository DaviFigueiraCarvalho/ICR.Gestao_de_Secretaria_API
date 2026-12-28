using ICR.Application.DTOs;
using System.Collections.Generic;

namespace ICR.Application.Interfaces
{
    public interface IMinisterRepository
    {
        Task<MinisterResponseDTO> AddAsync(MinisterDTO minister);
        Task<MinisterResponseDTO?> GetByIdAsync(long id);
        Task<IEnumerable<MinisterResponseDTO>> GetAllAsync(int page, int pageNumber, string? search = null);
        Task<IEnumerable<MinisterResponseDTO>> GetByChurchIdAsync(long churchId, int page = 1, int pageSize = 50, string? search = null); 
        Task<IEnumerable<MinisterRegistrationPendingDTO>> GetPendingRegistrationsAsync(int page = 1, int pageSize = 50);
        Task<IEnumerable<MinisterInsuredListDTO>> GetInsuredAsync(int page = 1, int pageSize = 50);
        Task<IEnumerable<MinisterBirthdayDTO>> GetBirthdaysByMonthAsync(int month, int page = 1, int pageSize = 50);
        Task<IEnumerable<MinisterBirthdayDTO>> GetWeddingAnniversariesByMonthAsync(int month, int page = 1, int pageSize = 50);
        Task<MinisterResponseDTO> UpdateAsync(long id, MinisterPatchDTO dto);
        Task<MinisterResponseDTO> DeleteAsync(long id);

    }
}
