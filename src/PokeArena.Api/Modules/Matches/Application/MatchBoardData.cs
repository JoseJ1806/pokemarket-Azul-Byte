using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.GameEngine;

namespace PokeArena.Api.Modules.Matches.Application;

// LOS DATOS FIJOS DEL TABLERO DE UNA PARTIDA (módulo Partida, ADR-010).
//
// Es todo lo que el tablero necesita y que NUNCA cambia durante la partida:
// - la preparación: las 3 ubicaciones copiadas del catálogo y el orden barajado de cada deck;
// - las cartas de los dos decks (nombre, costo, poder, imagen...), copiadas la primera vez que
//   alguien consulta la partida.
//
// Por no cambiar, se guarda en la caché (Redis) y no hay que invalidarla cuando pasa algo en la
// partida: el estado y el resultado NO están aquí, se leen siempre de PostgreSQL (MatchProgress).
//
// Contiene el orden de los decks, que ningún jugador puede ver: vive solo en el servidor (la caché
// es interna, como la base de datos) y MatchViewReader elige lo que ve cada jugador.
public sealed record MatchBoardData(
    Guid MatchId,
    IReadOnlyList<MatchLocationSnapshot> Locations,
    IReadOnlyList<int> ChallengerDeckOrder,
    IReadOnlyList<int> OpponentDeckOrder,
    IReadOnlyList<MatchCardView> Cards)
{
    // La preparación tal como la usa el motor de juego (TurnRules).
    public MatchSetup ToSetup() =>
        new(
            Locations.Select(location => location.ToEngine()).ToList(),
            ChallengerDeckOrder,
            OpponentDeckOrder);

    public IReadOnlyDictionary<int, MatchCardView> CardsById() =>
        Cards.ToDictionary(card => card.CardId);
}

// PUERTO: la caché de los datos fijos del tablero. El adaptador (DistributedMatchBoardCache) usa
// Redis cuando está configurado. Si la caché falla, GetAsync devuelve null y SetAsync no hace
// nada: la caché es una optimización y la partida se arma igual desde PostgreSQL (RNF-DIS-04).
public interface IMatchBoardCache
{
    Task<MatchBoardData?> GetAsync(Guid matchId, CancellationToken cancellationToken);

    Task SetAsync(MatchBoardData board, CancellationToken cancellationToken);
}

// LECTURA CON CACHÉ (cache-aside) de los datos fijos del tablero:
// 1. Se pide a la caché.
// 2. Si no está (o la caché no responde), se arma desde PostgreSQL: la fila de la partida y una
//    sola consulta con las cartas de los dos decks.
// 3. Se guarda en la caché para las siguientes consultas, de los dos jugadores.
public sealed class MatchBoardSource(IMatchResultRepository matches, IMatchBoardCache cache)
{
    public async Task<MatchBoardData> GetAsync(Guid matchId, CancellationToken cancellationToken)
    {
        var cached = await cache.GetAsync(matchId, cancellationToken);
        if (cached is not null)
            return cached;

        var board = await matches.FindBoardDataAsync(matchId, cancellationToken)
            ?? throw new MatchStateException(matchId, $"La partida {matchId} no existe.");
        await cache.SetAsync(board, cancellationToken);
        return board;
    }
}
