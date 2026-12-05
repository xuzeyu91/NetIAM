using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Distributed;
using NetIAM.Infrastructure.Extensions;
using NetIAM.OpenApi;
using NetIAM.Infrastructure.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddNetIamInfrastructure(builder.Configuration);

builder.Services.AddOptions<OpenApiOptions>()
    .Bind(builder.Configuration.GetSection("OpenApi"));
builder.Services.AddSingleton<IOpenApiClientStore, ConfigurationOpenApiClientStore>();
builder.Services.AddSingleton<IOpenApiTokenService, OpenApiTokenService>();

if (builder.Configuration.GetValue("OpenApi:UseInMemoryTokenStore", false))
{
    builder.Services.AddSingleton<IDistributedCache, MemoryDistributedCache>();
}
else
{
    var redisConnectionString = builder.Configuration.GetConnectionString("Redis") ?? "localhost:6379";
    builder.Services.AddStackExchangeRedisCache(options => { options.Configuration = redisConnectionString; });
}

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = OpenApiTokenAuthenticationHandler.SchemeName;
    options.DefaultChallengeScheme = OpenApiTokenAuthenticationHandler.SchemeName;
})
.AddScheme<AuthenticationSchemeOptions, OpenApiTokenAuthenticationHandler>(
    OpenApiTokenAuthenticationHandler.SchemeName,
    null);

builder.Services.AddAuthorization(options =>
{
    foreach (var scope in OpenApiScopes.All)
    {
        options.AddPolicy(scope, policy => policy.RequireClaim("scope", scope));
    }
});

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", service = "NetIAM.OpenApi" }))
    .AllowAnonymous();

app.MapOpenApiEndpoints();

using (var scope = app.Services.CreateScope())
{
    var seeder = scope.ServiceProvider.GetRequiredService<INetIamDataSeeder>();
    await seeder.SeedAsync();
}

app.Run();
