using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Nodus.Api.Data;
using Nodus.Api.Middleware;
using Nodus.Api.Services;
using Nodus.Infrastructure.Email;
using Nodus.Infrastructure;
using Nodus.Application.Generations;
using Nodus.Application.Interfaces;
using Microsoft.AspNetCore.HttpOverrides;
using Nodus.Infrastructure.Auth;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString));
builder.Services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

builder.Services.Configure<DatabaseSettings>(builder.Configuration.GetSection(DatabaseSettings.SectionName));

builder.Services.AddHealthChecks()
    .AddNpgSql(
        connectionString!,
        name: "database",
        timeout: TimeSpan.FromSeconds(5));

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    // The product name the users see; the code keeps the Nodus name until after the demo.
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "NodiSpace API", Version = "v1" });
    options.AddSecurityDefinition("bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Paste your JWT accessToken here"
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("bearer", document)] = []
    });
});

builder.Services.AddOptions<CorsSettings>()
    .Bind(builder.Configuration.GetSection(CorsSettings.SectionName))
    .Validate(
        CorsPolicies.AreSettingsValid,
        "Cors configuration must define at least one AllowedOrigins or AllowedOriginPatterns entry, and each pattern must have the format scheme://prefix*suffix with a single '*'.")
    .ValidateOnStart();

var corsSettings = builder.Configuration.GetSection(CorsSettings.SectionName).Get<CorsSettings>() ?? new CorsSettings();
builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicies.AllowedWebOrigins, policy =>
        policy.SetIsOriginAllowed(origin => CorsPolicies.IsOriginAllowed(origin, corsSettings))
              .AllowAnyMethod()
              .AllowAnyHeader());
});

var jwtSettings = builder.Configuration.GetSection(JwtSettings.SectionName).Get<JwtSettings>()!;

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtSettings.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtSettings.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.Secret))
        };
        options.Events = new JwtBearerEvents { OnTokenValidated = TokenVersionValidation.ValidateAsync };
    });

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddAppRateLimiters(builder.Configuration);
builder.Services.AddAppOutputCache();

builder.Services.AddEmailServices(builder.Configuration);
builder.Services.AddScoped<RoadmapService>();
builder.Services.AddScoped<NodeService>();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});
builder.Services.AddScoped<GenerationService>();
// The clock for new code (tests use FakeTimeProvider). TryAdd: Nodus.Agent also registers it in Ai:Mode = Embedded.
builder.Services.TryAddSingleton(TimeProvider.System);

var app = builder.Build();

await app.ApplyMigrationsIfEnabledAsync();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseSwagger();
app.UseSwaggerUI();

app.UseCors(CorsPolicies.AllowedWebOrigins);
app.UseOutputCache();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();
app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResponseWriter = async (context, report) =>
    {
        var response = new
        {
            status = report.Status.ToString(),
            checks = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString()
            })
        };

        await context.Response.WriteAsJsonAsync(response, context.RequestAborted);
    }
}).AllowAnonymous().DisableRateLimiting();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous().DisableRateLimiting();

app.Run();