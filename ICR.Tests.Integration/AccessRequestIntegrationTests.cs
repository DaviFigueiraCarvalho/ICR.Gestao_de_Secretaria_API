using System;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using ICR.Application.DTOs;
using ICR.Application.Services;
using ICR.Domain.Model;
using ICR.Domain.Model.CellAggregate;
using ICR.Domain.Model.ChurchAggregate;
using ICR.Domain.Model.FamilyAggregate;
using ICR.Domain.Model.FederationAggregate;
using ICR.Domain.Model.MemberAggregate;
using ICR.Infra;
using Microsoft.Extensions.DependencyInjection;

namespace ICR.Tests.Integration
{
    public class AccessRequestIntegrationTests : BaseIntegrationTest
    {
        public AccessRequestIntegrationTests(CustomWebApplicationFactory factory) : base(factory) { }

        [Theory]
        [InlineData("Davi Figueira Carvalho", "davi_carvalho", "Davi@2027")]
        [InlineData("  JOÃO da  Silva ", "joao_silva", "Joao@2027")]
        [InlineData("Ana", "ana", "Ana@2027")]
        public void DefaultCredentials_FollowTheRule(string name, string username, string password)
        {
            Assert.Equal((username, password), DefaultCredentials.For(name, 2027));
        }

        [Fact]
        public async Task NewFamilyRequest_IsReviewedAndApprovedWithTheCreatedMember()
        {
            long churchId, memberId;
            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ConnectionContext>();
                var federation = new Federation("Área Nova", null, default);
                db.Add(federation); await db.SaveChangesAsync();
                var church = new Church("Igreja Nova", new Address(null, null, null, null, null, null, null, null), federation.Id);
                db.Add(church); await db.SaveChangesAsync();
                var cell = new Cell("Célula Nova", default, church.Id, null);
                db.Add(cell); await db.SaveChangesAsync();
                var family = new Family("Família Nova", church.Id, cell.Id, null, null, null);
                db.Add(family); await db.SaveChangesAsync();
                var member = new Member(family.Id, "Marta Nova Lima", GenderType.MULHER, new DateOnly(1990, 1, 1), true,
                    MemberRole.Outros, null, ClassType.MULHERES);
                db.Add(member); await db.SaveChangesAsync();
                (churchId, memberId) = (church.Id, member.Id);
            }

            var request = new NewFamilyRequestDTO(2, new NewPersonDTO(" Marta Nova Lima ", new DateOnly(1990, 1, 1), "(21) 99999-0000"),
                new NewPersonDTO("Pedro Lima", new DateOnly(1988, 5, 5), null), new DateOnly(2015, 3, 3), churchId, null);
            var minor = request with { Requester = request.Requester with { BirthDate = DateOnly.FromDateTime(DateTime.Today.AddYears(-10)) } };

            Assert.False((await _client.PostAsJsonAsync("/api/v1/access-requests/new-family", minor)).IsSuccessStatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsJsonAsync("/api/v1/access-requests/new-family", request)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsJsonAsync("/api/v1/access-requests/new-family", request)).StatusCode);

            await LoginAndAuthenticateAsync("admin", "Password123!");
            var pending = Assert.Single((await _client.GetFromJsonAsync<AccessRequestDTO[]>("/api/v1/access-requests"))!);
            Assert.Equal(("Marta Nova Lima", "Igreja Nova", "21999990000"), (pending.Name, pending.ChurchName, pending.NewFamily!.Requester.Phone));

            var withoutMember = await _client.PostAsJsonAsync($"/api/v1/access-requests/{pending.Id}/approve", new { });
            Assert.False(withoutMember.IsSuccessStatusCode);
            var approval = await _client.PostAsJsonAsync($"/api/v1/access-requests/{pending.Id}/approve", new { memberId });
            Assert.Equal("marta_lima", (await approval.Content.ReadFromJsonAsync<AccessCredentialsDTO>())!.Username);
        }

        [Fact]
        public async Task RequestAndApprove_CreatesAWorkingLogin()
        {
            long adultId, childId;
            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ConnectionContext>();
                var federation = new Federation("Área Teste", null, default);
                db.Add(federation); await db.SaveChangesAsync();
                var church = new Church("Igreja Teste", new Address(null, null, null, null, null, null, null, null), federation.Id);
                db.Add(church); await db.SaveChangesAsync();
                var cell = new Cell("Célula Teste", default, church.Id, null);
                db.Add(cell); await db.SaveChangesAsync();
                var family = new Family("Família Teste", church.Id, cell.Id, null, null, null);
                db.Add(family); await db.SaveChangesAsync();

                Member New(string name, int age) => new(family.Id, name, GenderType.HOMEM,
                    DateOnly.FromDateTime(DateTime.Today.AddYears(-age)), false, MemberRole.Outros, null, ClassType.HOMENS);
                var adult = New("Davi Figueira Carvalho", 30);
                var child = New("Davi Criança Carvalho", 10);
                db.AddRange(adult, child); await db.SaveChangesAsync();
                (adultId, childId) = (adult.Id, child.Id);
            }

            // público: só adultos, e nada com menos de 3 letras
            var found = await _client.GetFromJsonAsync<AccessCandidateDTO[]>("/api/v1/access-requests/candidates?name=davi");
            Assert.Equal(new AccessCandidateDTO(adultId, "Davi Figueira Carvalho", "Igreja Teste", "Célula Teste"), Assert.Single(found!));
            Assert.Empty((await _client.GetFromJsonAsync<AccessCandidateDTO[]>("/api/v1/access-requests/candidates?name=da"))!);

            Assert.False((await _client.PostAsJsonAsync("/api/v1/access-requests", new { memberId = childId, phone = "21977776666" })).IsSuccessStatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsJsonAsync("/api/v1/access-requests", new { memberId = adultId, phone = "(21) 97777-6666" })).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsJsonAsync("/api/v1/access-requests", new { memberId = adultId, phone = "(21) 97777-6666" })).StatusCode);

            // aprovação exige login
            Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/v1/access-requests")).StatusCode);
            await LoginAndAuthenticateAsync("admin", "Password123!");

            var pending = Assert.Single((await _client.GetFromJsonAsync<AccessRequestDTO[]>("/api/v1/access-requests"))!);
            Assert.Equal("21977776666", pending.Phone);
            var approval = await _client.PostAsync($"/api/v1/access-requests/{pending.Id}/approve", null);
            var credentials = (await approval.Content.ReadFromJsonAsync<AccessCredentialsDTO>())!;
            Assert.Equal($"Davi@{DateTime.Today.Year}", credentials.Password);
            // o login vai para o número digitado no pedido
            Assert.Equal("5521977776666", credentials.Phone);
            Assert.Empty((await _client.GetFromJsonAsync<AccessRequestDTO[]>("/api/v1/access-requests"))!);

            ClearAuthentication();
            var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new { credentials.Username, credentials.Password });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }
    }
}
