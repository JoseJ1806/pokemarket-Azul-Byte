using System.Text;
using System.Text.Json;
using System.Globalization;
using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Azure.Identity;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using PokeArena.Api.Data;
using PokeArena.Api.Models;
using PokeArena.Api.Modules.Catalog;
using PokeArena.Api.Modules.Identity;
using PokeArena.Api.Modules.Images;
using PokeArena.Api.Modules.Locations;
using PokeArena.Api.Modules.Catalog.Domain;
using PokeArena.Api.Modules.Collection;  
using PokeArena.Api.Modules.Matches;
using PokeArena.Api.Modules.Matchmaking;
using PokeArena.Api.Shared.Observability;
using PokeArena.Api.Shared.Configuration;

// ARCHIVO PRINCIPAL DE LA API.
// Aquí se registra la configuración, PostgreSQL y los módulos. La autenticación y la
// autorización viven desde el Sprint 2 en el módulo Identidad (IdentityModule).
// También se define GET /api/cards, que recibe filtros HTTP, consulta Card mediante
// PokeArenaDbContext y devuelve el JSON que consume el cliente de PokeArena.
// Crea el constructor de la aplicación y carga appsettings, variables de entorno
// y los servicios propios de ASP.NET Core.
var builder = WebApplication.CreateBuilder(args);

var keyVaultUri = builder.Configuration["KeyVault:VaultUri"];
if (!string.IsNullOrWhiteSpace(keyVaultUri))
{
    builder.Configuration.AddAzureKeyVault(
        new Uri(keyVaultUri),
        new DefaultAzureCredential());
}

RequiredSecretValidator.Validate(builder.Configuration);

// OBSERVABILIDAD (Sprint 4): logs estructurados por consola con identificador de correlación y
// manejador global de excepciones con ProblemDetails. Ver Shared/Observability.
builder.AddObservability();

// Registra la documentación OpenAPI disponible durante el desarrollo.
builder.Services.AddOpenApi();
var redisConfiguration = builder.Configuration["Cache:Redis:Configuration"];
if (!string.IsNullOrWhiteSpace(redisConfiguration))
{
    try
    {
        var redis = StackExchange.Redis.ConnectionMultiplexer.Connect(redisConfiguration);
        builder.Services.AddSingleton<StackExchange.Redis.IConnectionMultiplexer>(redis);
        builder.Services.AddStackExchangeRedisCache(options =>
            options.Configuration = redisConfiguration);
    }
    catch (StackExchange.Redis.RedisConnectionException)
    {
        Console.Error.WriteLine(
            "Redis no esta disponible; se usara caché local. "
            + "No se imprimirán detalles de conexion ni valores secretos.");
        builder.Services.AddDistributedMemoryCache();
    }
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.Configure<PokeArena.Api.Modules.Catalog.Application.CatalogCacheOptions>(
    builder.Configuration.GetSection("Cache"));

// MÓDULO IDENTIDAD Y ACCESO (Sprint 2).
// Antes aquí estaba la validación de JWT y la política AdminOnly. Se movieron a
// Modules/Identity/IdentityModule.cs, que ahora también registra el inicio de sesión
// con Google. Ahí se explica cada paso.
builder.Services.AddIdentityModule(builder.Configuration);

// Conecta la API con PostgreSQL y permite inyectar el DbContext en los endpoints.
builder.Services.AddDbContext<PokeArenaDbContext>(options =>
    // La cadena DefaultConnection se encuentra en la configuración de la API.
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("DefaultConnection")));
// Cada módulo registra sus puertos, adaptadores y casos de uso.
builder.Services.AddImagesModule();
builder.Services.AddCatalogModule();
builder.Services.AddLocationsModule();
builder.Services.AddCollectionModule(); 
builder.Services.AddMatchesModule();
builder.Services.AddMatchmakingModule();

// Construye la aplicación con todos los servicios registrados arriba.
var app = builder.Build();


// Debe ir PRIMERO: asigna el identificador de correlación, escribe una línea de log por solicitud
// y atrapa las excepciones no controladas de todo lo que viene después.
app.UseObservability();

if (app.Environment.IsDevelopment())
{
    // OpenAPI permite inspeccionar los endpoints mientras se desarrolla localmente.
    app.MapOpenApi();
}

app.UseHttpsRedirection();
// El orden importa: primero se identifica al usuario y luego se comprueba su rol.
// Por eso RequireAuthorization puede producir 401 o 403 correctamente.
app.UseAuthentication();
app.UseAuthorization();
if (Directory.Exists("wwwroot"))
    app.UseStaticFiles();

// Devuelve las habilidades existentes para que el formulario de Crear Carta
// seleccione un código válido, incluyendo HAB-000.
app.MapGet("/api/abilities", async (
    PokeArenaDbContext db,
    CancellationToken cancellationToken) =>
    Results.Ok(await db.Abilities.AsNoTracking()
        .OrderBy(ability => ability.Code)
        .Select(ability => new
        {
            ability.Code,
            ability.Name,
            ability.Trigger,
            ability.Effect,
            ability.AffectedType,
            ability.IsEvolution,
            ability.TargetCardCode
        })
        .ToListAsync(cancellationToken)))
    .WithName("ListAbilities")
    .RequireAuthorization("AdminOnly");

// Los endpoints de Crear Carta viven en el módulo Catálogo (Modules/Catalog/Http).
app.MapCatalogEndpoints();
app.MapLocationsEndpoints();
// POST /api/auth/google y GET /api/me (Sprint 2, Inicio de sesión con proveedor).
app.MapIdentityEndpoints();
app.MapCollectionEndpoints();
app.MapMatchmakingEndpoints();
// GET /api/me/matches/{id} y POST .../surrender (rendirse, US #135 y #136).
app.MapMatchesEndpoints();

app.Run();

public partial class Program;