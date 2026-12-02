using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System;
using System.Linq;
using ICR.Infra;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using ICR.Domain.Model.UserRoleAgreggate;
using BCrypt.Net;
using ICR.Domain.Model.MemberAggregate;
using ICR.Domain.Model;
using ICR.Domain.Model.ChurchAggregate;

namespace ICR.Tests.Integration
{
    // A Fábrica customizada é responsável por subir a API de testes substituindo dependências reais 
    // por mocks e fakes (ex: InMemoryDatabase ao invés de PostgreSQL)
    public class CustomWebApplicationFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Opcional: Define ambiente como Testing para pular certas verificações no Program.cs
            builder.UseEnvironment("Testing");
            Environment.SetEnvironmentVariable("ROOTUSERNAME", "root");
            Environment.SetEnvironmentVariable("ROOTPASSWORD", "RootPass123!");
            Environment.SetEnvironmentVariable("JWT_KEY", "ChaveSecretaMuitoLongaParaTesteQueNãoVaiPraProducao32Bits");

            builder.ConfigureServices(services =>
            {
                services.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, TestIpStartupFilter>();
            });

            builder.ConfigureServices(services =>
            {
                // 1. Localiza a configuração atual do DbContext da infraestrutura principal (EF/Postgres)
                var efDescriptors = services.Where(d => 
                    d.ServiceType == typeof(DbContextOptions<ConnectionContext>) ||
                    d.ServiceType == typeof(DbContextOptions) ||
                    d.ServiceType == typeof(System.Data.Common.DbConnection) ||
                    d.ServiceType.Namespace != null && d.ServiceType.Namespace.Contains("EntityFrameworkCore")
                ).ToList();

                // 2. Se achar, remove a injeção atual baseada em banco de dados real
                foreach (var descriptor in efDescriptors)
                {
                    services.Remove(descriptor);
                }

                // Removemos o HostedService (Job) para não rodar paralelamente durante os testes e estragar transações
                // O tipo exato depende do namespace, mas por padrão ele herda de IHostedService.
                var hostedServices = services.Where(s => s.ServiceType == typeof(IHostedService)).ToList();
                foreach (var svc in hostedServices)
                {
                    // Removendo o Job Agendado "MonthlyReferenceJob" que fica em background
                    if (svc.ImplementationType != null && svc.ImplementationType.Name.Contains("MonthlyReferenceJob"))
                    {
                        services.Remove(svc);
                    }
                }

                // 3. Adiciona o DbContext usando o Entity Framework InMemory
                // Gera um nome único por teste para garantir isolamento limpo
                string dbName = $"InMemoryDbForTesting_{Guid.NewGuid()}";
                services.AddDbContext<ConnectionContext>(options =>
                {
                    options.UseInMemoryDatabase(dbName);
                });

                // A inicialização (EnsureCreated) já é feita no Program.cs na proteção de escopo ao subir a aplicação, 
                // então não precisamos forçar o BuildServiceProvider aqui (o que também causa exceções no EF).

                // Seed test data
                services.AddHostedService<TestDatabaseSeeder>();
            });
        }
    }

    public class TestDatabaseSeeder : IHostedService
    {
        private readonly IServiceProvider _serviceProvider;

        public TestDatabaseSeeder(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            using var scope = _serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ConnectionContext>();
            await context.Database.EnsureCreatedAsync(cancellationToken);

            // Program.cs já cria o usuário root; o seed dos testes só depende de "admin" não existir
            if (!context.Users.Any(u => u.Username == "admin"))
            {
                // Criar phones opcionais para membros
                Phone? adminPhone = null;
                try
                {
                    adminPhone = new Phone("BR", "11999999999");
                }
                catch { }

                Phone? userPhone = null;
                try
                {
                    userPhone = new Phone("BR", "11988888888");
                }
                catch { }

                var adminMember = new Member(0, "Admin Member", GenderType.HOMEM, DateOnly.FromDateTime(DateTime.Now), true, MemberRole.Outros, adminPhone, ClassType.HOMENS);
                var userMember = new Member(0, "User Member", GenderType.MULHER, DateOnly.FromDateTime(DateTime.Now), true, MemberRole.Outros, userPhone, ClassType.MULHERES);

                context.Members.AddRange(adminMember, userMember);
                await context.SaveChangesAsync(cancellationToken);

                context.Users.Add(new User(adminMember.Id, "admin", BCrypt.Net.BCrypt.HashPassword("Password123!"), User.UserScope.NATIONAL));
                context.Users.Add(new User(userMember.Id, "user", BCrypt.Net.BCrypt.HashPassword("UserPass123!"), User.UserScope.CHURCH));

                await context.SaveChangesAsync(cancellationToken);
            }
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

namespace ICR.Tests.Integration
{
    // O TestServer não tem IP remoto; o teste informa um IP via header X-Test-Ip para o rate limit por IP
    public class TestIpStartupFilter : Microsoft.AspNetCore.Hosting.IStartupFilter
    {
        public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
        {
            app.Use(async (ctx, nxt) =>
            {
                if (ctx.Request.Headers.TryGetValue("X-Test-Ip", out var ip) && !string.IsNullOrEmpty(ip))
                    ctx.Connection.RemoteIpAddress = new System.Net.IPAddress(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(ip!)));
                await nxt();
            });
            next(app);
        };
    }
}
