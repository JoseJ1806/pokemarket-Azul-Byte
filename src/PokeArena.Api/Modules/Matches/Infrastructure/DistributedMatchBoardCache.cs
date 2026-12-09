using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using PokeArena.Api.Modules.Matches.Application;

namespace PokeArena.Api.Modules.Matches.Infrastructure;

// Configuración de la caché de la partida (sección "Cache:Matches" de appsettings).
public sealed class MatchBoardCacheOptions
{
    public const string SectionName = "Cache:Matches";

    // Cuánto dura una entrada. Una partida dura unos 3 minutos (5 s de cuenta regresiva y 6 turnos
    // de 30 s), así que 10 minutos cubren la partida entera con margen.
    public int TtlSeconds { get; set; } = 600;

    // Tope de TtlSeconds, por si la configuración trae un valor demasiado grande.
    public int MaximumTtlSeconds { get; set; } = 3600;

    // Después de una falla de la caché, cuánto tiempo esta instancia no la vuelve a intentar.
    public int PauseAfterFailureSeconds { get; set; } = 30;
}

// ADAPTADOR DE SALIDA: CACHÉ DE LOS DATOS FIJOS DE LA PARTIDA (ADR-010, módulo Partida).
//
// Usa IDistributedCache, el mismo servicio que la caché del catálogo (ADR-005): Redis cuando
// Program.cs lo configura y memoria local en desarrollo o si Redis no estaba al arrancar.
//
// - LLAVE: "match-board-v1:{matchId}". La versión cambia si cambia la forma de MatchBoardData, así
//   una instancia nueva nunca lee una entrada con el formato anterior.
// - TTL: absoluto, 10 minutos por defecto (TtlSeconds), con tope MaximumTtlSeconds.
// - INVALIDACIÓN: no hace falta por eventos. Lo guardado (preparación y cartas de los decks) no
//   cambia durante la partida (RNF-INT-07: la partida usa las versiones del inicio). El estado y el
//   resultado nunca se guardan aquí. Las entradas mueren por su TTL.
// - SI REDIS CAE: cualquier error de la caché se registra como Warning y se trata como "no está";
//   la partida se arma desde PostgreSQL y la respuesta es la misma (RNF-DIS-04). Para no esperar el
//   tiempo de espera de Redis en cada consulta, esta instancia deja de usar la caché durante
//   PauseAfterFailureSeconds y después vuelve a intentar. Esa pausa no guarda datos de la partida,
//   así que la API sigue sin estado de negocio en memoria (RNF-REN-03).
// - ENTRADA DAÑADA: si no se puede leer, se trata como "no está" y se reemplaza al guardarla.
public sealed class DistributedMatchBoardCache(
    IDistributedCache cache,
    IOptions<MatchBoardCacheOptions> options,
    TimeProvider clock,
    ILogger<DistributedMatchBoardCache> logger) : IMatchBoardCache
{
    public const string KeyPrefix = "match-board-v1:";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    // Hasta cuándo (en ticks UTC) esta instancia no usa la caché, tras una falla.
    private long pausedUntilTicks;

    public static string KeyFor(Guid matchId) => KeyPrefix + matchId.ToString("N");

    public TimeSpan Ttl
    {
        get
        {
            var settings = options.Value;
            var seconds = Math.Clamp(settings.TtlSeconds, 1, Math.Max(1, settings.MaximumTtlSeconds));
            return TimeSpan.FromSeconds(seconds);
        }
    }

    public async Task<MatchBoardData?> GetAsync(Guid matchId, CancellationToken cancellationToken)
    {
        if (IsPaused())
            return null;

        string? cached;
        try
        {
            cached = await cache.GetStringAsync(KeyFor(matchId), cancellationToken);
        }
        catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
        {
            Pause(exception, "leer", matchId);
            return null;
        }

        if (cached is null)
        {
            logger.LogDebug("Caché de la partida {MatchId}: no está; se arma desde PostgreSQL.", matchId);
            return null;
        }

        try
        {
            var board = JsonSerializer.Deserialize<MatchBoardData>(cached, SerializerOptions);
            if (board is not null && board.MatchId == matchId)
                return board;
        }
        catch (JsonException)
        {
            // Se trata igual que una entrada vacía: se arma desde PostgreSQL y se reemplaza.
        }

        logger.LogWarning("Caché de la partida {MatchId}: la entrada no se pudo leer; se reemplaza.", matchId);
        return null;
    }

    public async Task SetAsync(MatchBoardData board, CancellationToken cancellationToken)
    {
        if (IsPaused())
            return;

        try
        {
            await cache.SetStringAsync(
                KeyFor(board.MatchId),
                JsonSerializer.Serialize(board, SerializerOptions),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Ttl },
                cancellationToken);
        }
        catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
        {
            Pause(exception, "guardar", board.MatchId);
        }
    }

    private bool IsPaused() =>
        clock.GetUtcNow().UtcTicks < Interlocked.Read(ref pausedUntilTicks);

    private void Pause(Exception exception, string operation, Guid matchId)
    {
        var seconds = Math.Max(0, options.Value.PauseAfterFailureSeconds);
        Interlocked.Exchange(ref pausedUntilTicks, clock.GetUtcNow().AddSeconds(seconds).UtcTicks);
        logger.LogWarning(
            exception,
            "Caché de partidas no disponible al {Operation} la partida {MatchId}; se usa PostgreSQL y se " +
            "vuelve a intentar en {PauseSeconds} s.",
            operation, matchId, seconds);
    }

    private static bool IsCancellation(Exception exception, CancellationToken cancellationToken) =>
        exception is OperationCanceledException && cancellationToken.IsCancellationRequested;
}
