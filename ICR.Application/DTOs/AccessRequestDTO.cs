using System;
using System.Collections.Generic;

namespace ICR.Application.DTOs
{
    public record AccessCandidateDTO(long MemberId, string Name, string ChurchName, string CellName);

    public record AccessRequestCreateDTO(long MemberId, string? Phone);

    public record NewPersonDTO(string Name, DateOnly BirthDate, string? Phone);

    /// <summary>Quem não se achou: os próprios dados e, se casado, os do cônjuge. Gender é o de quem pede (1 homem, 2 mulher).</summary>
    public record NewFamilyRequestDTO(int Gender, NewPersonDTO Requester, NewPersonDTO? Spouse,
        DateOnly? WeddingDate, long ChurchId, long? CellId);

    public record CellOptionDTO(long Id, string Name);

    public record ChurchOptionDTO(long Id, string Name, List<CellOptionDTO> Cells);

    public record AccessRequestDTO(long Id, long? MemberId, string Name, string ChurchName, string CellName,
        DateTime CreatedAt, NewFamilyRequestDTO? NewFamily, string Phone, string? RegisteredPhone);

    /// <summary>MemberId só é usado no pedido de família nova: o membro que acabou de ser cadastrado.</summary>
    public record AccessApprovalDTO(long? MemberId);

    /// <summary>Só a federação vê, na aprovação. Phone é o número digitado no pedido, com o 55.</summary>
    public record AccessCredentialsDTO(string Username, string Password, string Name, string Phone);
}
