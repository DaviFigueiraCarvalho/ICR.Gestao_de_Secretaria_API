using AutoMapper;
using ICR.API.Authorization;
using ICR.Application.Mapping;
using ICR.Application.Services;
using ICR.Domain.Model;
using ICR.Domain.Model.CellAggregate;
using ICR.Domain.Model.FamilyAggregate;
using ICR.Domain.Model.FederationAggregate;
using ICR.Domain.Model.MinisterAggregate;
using ICR.Domain.Model.RepassAggregate;
using ICR.Domain.Model.UserRoleAgreggate;
using ICR.Infra;
using ICR.Infra.Data.Repositories;
using ICR.Infra.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Npgsql;
using System.Text;

public partial class Program
{
    private static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Configuration.AddEnvironmentVariables();
        builder.Services.AddSingleton<TokenService>();
        builder.Services.AddScoped<AuthService>();

        // Add services to the container
        builder.Services.AddMemoryCache();
        builder.Services.AddSingleton<ICR.Infra.RealtimeHub>();
        builder.Services.AddHostedService<ICR.API.PendingOrdersWorker>();
        builder.Services.AddControllers(o => { o.Filters.Add<ICR.API.PagingFilter>(); o.Filters.Add<ICR.API.PublishChangesFilter>(); });
        builder.Services.AddExceptionHandler<ICR.API.DomainExceptionHandler>();
        builder.Services.AddProblemDetails();

        // Só confia no X-Forwarded-For vindo de proxies de rede privada (Caddy/Cloudflared no Docker); fora disso o header é ignorado
        builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
            o.ForwardLimit = 1;
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
            foreach (var net in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8", "::1/128", "fc00::/7" })
                o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(net));
        });

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.GlobalLimiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: ip,
                    factory: partition => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        AutoReplenishment = true,
                        PermitLimit = 100, // Ajustado para ser mais amig�vel globalmente
                        QueueLimit = 0,
                        Window = TimeSpan.FromSeconds(10)
                    });
            });

            // Telas públicas de requisitar cadastro: freia quem tentar listar os membros nome a nome
            options.AddPolicy("Cadastro", context =>
            {
                var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                    ip,
                    partition => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        AutoReplenishment = true,
                        PermitLimit = 20,
                        QueueLimit = 0,
                        Window = TimeSpan.FromMinutes(1)
                    });
            });

            options.AddPolicy("Login", context =>
            {
                var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                    ip,
                    partition => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        AutoReplenishment = true,
                        PermitLimit = 5, // Limite estrito de 5 tentativas
                        QueueLimit = 0,
                        Window = TimeSpan.FromMinutes(1) // Por cada 1 minuto
                    });
            });
        });

        var baseDomainRaw = Environment.GetEnvironmentVariable("BASE_DOMAIN");
        var normalizedBaseDomain = baseDomainRaw?
            .Trim()
            .Trim('.')
            .ToLowerInvariant();

        builder.Services.AddCors(options =>
        {
            options.AddPolicy("DynamicCorsPolicy", policy =>
            {
                policy
                    .SetIsOriginAllowed(origin =>
                    {
                        if (string.IsNullOrWhiteSpace(normalizedBaseDomain))
                            return false;

                        if (string.IsNullOrWhiteSpace(origin))
                            return false;

                        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
                            return false;

                        var host = uri.Host?
                            .Trim()
                            .Trim('.')
                            .ToLowerInvariant();

                        if (string.IsNullOrWhiteSpace(host))
                            return false;

                        if (host == normalizedBaseDomain)
                            return true;

                        return host.EndsWith("." + normalizedBaseDomain, StringComparison.Ordinal);
                    })
                    .AllowAnyMethod()
                    .AllowAnyHeader();
            });
        });

        // AutoMapper
        builder.Services.AddAutoMapper(cfg => cfg.AddMaps(typeof(DomainToDTOMapping)));

        // Swagger
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(c =>
        {
            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Name = "Authorization",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.ApiKey,
                Scheme = "Bearer"
            });

            c.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                },
                Scheme = "oauth2",
                Name = "Bearer",
                In = ParameterLocation.Header
            },
            new List<string>()
        }
            });
        });

        // Connection string (supports ConnectionStrings__DefaultConnection and DATABASE_URL from platform)
        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
        var databaseUrl = Environment.GetEnvironmentVariable("DATABASE_URL");
        if (!string.IsNullOrWhiteSpace(databaseUrl))
        {
            var uri = new Uri(databaseUrl);
            var userInfo = uri.UserInfo.Split(':', 2);
            var npgBuilder = new NpgsqlConnectionStringBuilder
            {
                Host = uri.Host,
                Port = uri.Port,
                Database = uri.AbsolutePath.TrimStart('/'),
                Username = userInfo.Length > 0 ? userInfo[0] : string.Empty,
                Password = userInfo.Length > 1 ? userInfo[1] : string.Empty,
                SslMode = SslMode.Require
            };
            connectionString = npgBuilder.ToString();
        }

        if (string.IsNullOrWhiteSpace(connectionString) || connectionString.Contains("REDACTED") || connectionString.Contains("CHANGE_ME"))
        {
            if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"))
            {
                connectionString = "Host=localhost;Port=5432;Database=icr_connect;Username=icradmin;Password=root";
            }
            else
            {
                throw new InvalidOperationException("DefaultConnection não configurada. Defina ConnectionStrings__DefaultConnection (ou DATABASE_URL) antes de iniciar a aplicação.");
            }
        }

        var port = Environment.GetEnvironmentVariable("PORT");
        if (!string.IsNullOrWhiteSpace(port))
            Environment.SetEnvironmentVariable("ASPNETCORE_URLS", $"http://0.0.0.0:{port}");

        // Limiar da busca aproximada (operador <% do pg_trgm; o padrão 0.6 quase não perdoa erro;
        // com 0.4, "davi" casava com todo "da Silva")
        connectionString = new NpgsqlConnectionStringBuilder(connectionString) { Options = "-c pg_trgm.word_similarity_threshold=0.5" }.ConnectionString;

        builder.Services.AddDbContext<ConnectionContext>(options =>
            options.UseNpgsql(connectionString)
        );
        builder.Services.AddHostedService<MonthlyReferenceJob>();
        builder.Services.AddHealthChecks();

        // Reposit�rio
        builder.Services.AddTransient<IFederationRepository, FederationRepository>();
        builder.Services.AddTransient<IChurchRepository, ChurchRepository>();
        // register concrete repositories (interfaces differ across implementations in this solution)
        builder.Services.AddTransient<ICellRepository, CellRepository>();
        builder.Services.AddTransient<IFamilyRepository, FamilyRepository>();
        builder.Services.AddTransient<IMemberRepository, MemberRepository>();
        builder.Services.AddTransient<IMinisterRepository, MinisterRepository>();
        builder.Services.AddTransient<IRepassRepository, RepassRepository>();
        builder.Services.AddTransient<IUserRoleRepository, UserRoleRepository>();
        builder.Services.AddTransient<AccessRequestRepository>();
        builder.Services.AddSingleton<AccessRequestStore>();
        builder.Services.AddTransient<IDashboardRepository, DashboardRepository>();
        builder.Services.AddHttpClient<CalculadoraService>(c =>
        {
            c.BaseAddress = new Uri("https://api.mercadopago.com");
            c.Timeout = TimeSpan.FromSeconds(30);
        });
        builder.Services.AddHttpClient<MercadoPagoService>(c =>
        {
            c.BaseAddress = new Uri("https://api.mercadopago.com");
            c.Timeout = TimeSpan.FromSeconds(30);
        });


        // JWT
        var secret = Environment.GetEnvironmentVariable("JWT_KEY") ?? builder.Configuration["JWT_KEY"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            if (builder.Environment.IsDevelopment())
                secret = "dev-only-jwt-secret-key-minimum-32-chars!";
            else
                throw new InvalidOperationException(
                    "JWT_KEY não configurado. Defina a variável de ambiente JWT_KEY ou a chave 'JWT_KEY' no arquivo de configuração antes de iniciar a aplicação.");
        }

        var key = Encoding.ASCII.GetBytes(secret);
        builder.Services.AddAuthentication(x =>
        {
            x.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            x.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(x =>
        {
            x.RequireHttpsMetadata = builder.Environment.IsProduction();
            x.SaveToken = true;
            x.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(key),
                ValidateIssuer = false,
                // O refresh token (aud=refresh) não pode ser usado como access token
                ValidateAudience = true,
                ValidAudience = TokenService.AccessAudience
            };
        });

        builder.Services.AddSingleton<IAuthorizationHandler, ScopeAuthorizationHandler>();
        builder.Services.AddAuthorization(options =>
        {
            foreach (User.UserScope scope in Enum.GetValues<User.UserScope>())
            {
                options.AddPolicy(
                    AuthorizeScopeAttribute.BuildPolicyName(scope),
                    policy => policy
                        .RequireAuthenticatedUser()
                        .AddRequirements(new MinimumScopeRequirement(scope)));
            }
        });

        var app = builder.Build();
        var userroot = Environment.GetEnvironmentVariable("ROOTUSERNAME") ?? app.Configuration["ROOTUSERNAME"];
        var rootpass = Environment.GetEnvironmentVariable("ROOTPASSWORD") ?? app.Configuration["ROOTPASSWORD"];
        var applyMigrations = app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup");
        using (var scope = app.Services.CreateScope())
        {
            var services = scope.ServiceProvider;
            try
            {
                var context = services.GetRequiredService<ConnectionContext>();
                var logger = services.GetRequiredService<ILogger<Program>>();

                if (!context.Database.CanConnect())
                    throw new InvalidOperationException("Não foi possível conectar ao banco de dados.");

                if (applyMigrations && context.Database.IsRelational())
                {
                    try
                    {
                        const string initialMigrationId = "20260501224853_InitialCreate";

                        context.Database.ExecuteSqlRaw(@"
CREATE TABLE IF NOT EXISTS ""__EFMigrationsHistory"" (
    ""MigrationId"" character varying(150) NOT NULL,
    ""ProductVersion"" character varying(32) NOT NULL,
    CONSTRAINT ""PK___EFMigrationsHistory"" PRIMARY KEY (""MigrationId"")
);");

                        context.Database.ExecuteSqlRaw($@"
INSERT INTO ""__EFMigrationsHistory"" (""MigrationId"", ""ProductVersion"")
SELECT '{initialMigrationId}', '10.0.1'
WHERE EXISTS (
    SELECT 1
    FROM information_schema.tables
    WHERE table_schema = 'public' AND table_name = 'reference'
)
AND NOT EXISTS (
    SELECT 1
    FROM ""__EFMigrationsHistory""
    WHERE ""MigrationId"" = '{initialMigrationId}'
);");

                        context.Database.Migrate();
                    }
                    catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DuplicateTable || ex.SqlState == PostgresErrorCodes.DuplicateObject)
                    {
                        logger.LogWarning(ex, "Conflito de objeto já existente durante Migrate(). A API continuará ativa e o banco será tratado como legado.");
                    }
                }

                if (!context.Set<User>().Any())
                {
                    if (string.IsNullOrWhiteSpace(userroot) || string.IsNullOrWhiteSpace(rootpass))
                    {
                        if (app.Environment.IsDevelopment())
                        {
                            userroot = "admin";
                            rootpass = "admin123";
                        }
                        else
                        {
                            throw new InvalidOperationException("ROOTUSERNAME e ROOTPASSWORD devem ser definidos para inicializar o usuário root.");
                        }
                    }

                    var rootUser = new User(
                        null,
                        userroot,
                        BCrypt.Net.BCrypt.HashPassword(rootpass),
                        User.UserScope.NATIONAL
                    );
                    context.Add(rootUser);
                    context.SaveChanges();

                    var loggerSeed = services.GetRequiredService<ILogger<Program>>();
                    loggerSeed.LogInformation("Usuário root criado com sucesso. Username: {Username}", userroot);
                }
            }
            catch (Exception ex)
            {
                var logger = services.GetRequiredService<ILogger<Program>>();
                logger.LogCritical(ex, "Falha crítica na inicialização. Abortando.");
                throw;
            }
        }
        app.UseCors("DynamicCorsPolicy");

        app.UseForwardedHeaders();

        app.Use(async (context, next) =>
        {
            context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
            context.Response.Headers.Append("X-Frame-Options", "DENY");
            context.Response.Headers.Append("X-XSS-Protection", "1; mode=block");

            if (app.Environment.IsDevelopment())
            {
                context.Response.Headers.Append("Content-Security-Policy", "default-src 'self'; script-src 'self' 'unsafe-inline' 'unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data:;");
            }
            else
            {
                context.Response.Headers.Append("Content-Security-Policy", "default-src 'self'");
            }

            context.Response.Headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");
            await next();
        });

        // Pipeline
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/error");
            // Adicionado HSTS para aumentar a seguran�a em produ��o
            app.UseHsts();
        }
        else
        {
            app.UseExceptionHandler("/error-development");
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseHttpsRedirection();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();

    
        app.MapHealthChecks("/health");
        app.MapControllers();
        app.Run();
    }
}