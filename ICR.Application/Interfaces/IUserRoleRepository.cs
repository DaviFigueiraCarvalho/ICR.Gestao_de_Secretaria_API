using ICR.Domain.Model.UserRoleAgreggate;
﻿using ICR.Application.DTOs.UserRole;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ICR.Application.Interfaces
{
    public interface IUserRoleRepository
    {
        // ===== USER =====
        Task<UserResponseDTO> AddUserAsync(UserDTO user);
        Task<User?> GetUserEntityByUsernameAsync(string username);
        Task<UserResponseDTO?> GetUserByIdAsync(long userId);
        Task<UserResponseDTO?> GetUserByUsernameAsync(string username);
        Task<IEnumerable<UserResponseDTO>> GetAllUsersAsync(
            int page = 1,
            int pageSize = 50,
            string? search = null);
        Task<IEnumerable<UserResponseDTO>> GetFilteredUsersAsync(
            long? churchId,
            long? cellId,
            int page = 1,
            int pageSize = 50,
            string? search = null);
        Task<UserResponseDTO> UpdateUserAsync(long userId, UserPatchDTO user);
        Task<UserResponseDTO> DeleteUserAsync(long userId);

        // ===== ROLE =====
        Task<RoleResponseDTO> AddRoleAsync(RoleDTO role);
        Task<RoleResponseDTO?> GetRoleByIdAsync(long roleId);
        Task<RoleResponseDTO?> GetRoleByNameAsync(string name);
        Task<IEnumerable<RoleResponseDTO>> GetAllRolesAsync(int page = 1, int pageSize = 50);
        Task<RoleResponseDTO> UpdateRoleAsync(long roleId, RolePatchDTO role);
        Task<RoleResponseDTO> DeleteRoleAsync(long roleId);

        // ===== USER_ROLE =====
        Task<UserRoleResponseDTO> AddUserRoleAsync(long userId, long roleId);
        Task<UserRoleResponseDTO> RemoveUserRoleAsync(long userId, long roleId);

        Task<IEnumerable<RoleResponseDTO>> GetRolesByUserIdAsync(long userId, int page = 1, int pageSize = 50);
        Task<IEnumerable<UserResponseDTO>> GetUsersByRoleIdAsync(long roleId, int page = 1, int pageSize = 50);
    }
}
