using System.Text.Json;
using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.GameEngine;

namespace PokeArena.Api.Modules.Matches.Application;

// LECTOR DE LA PARTIDA VISTA POR UN JUGADOR (módulo Partida, capa de aplicación).
//
// Lo usan Consultar la partida y Rendirse, para que los dos respondan exactamente lo mismo. Arma
// el tablero así (US #129):
// 1. Con la hora del servidor y el inicio del turno 1, MatchTimeline dice la fase, el turno en
//    curso y cuánto le queda. Una partida terminada queda como estaba al terminar.
// 2. Con la preparación guardada, TurnRules calcula el estado de cada jugador al inicio de ese
//    turno: mano, deck, cementerio, cartas en las ubicaciones y energía. No se escribe nada.
// 3. Solo se muestran las cartas que el jugador puede ver: su mano, las ubicaciones y los
//    cementerios. Del deck (propio o del rival) y de la mano del rival solo salen cantidades.
//
// CACHÉ (ADR-010): la preparación y las cartas de los dos decks no cambian nunca, así que salen de
// MatchBoardSource (Redis, o PostgreSQL si Redis no las tiene o no responde). El estado y el
// resultado llegan en MatchProgress, leído siempre de PostgreSQL.
public sealed class MatchViewReader(
    IMatchResultRepository matches,
    MatchBoardSource boards,
    TimeProvider clock)
{
    public const string FinishedPhase = "Finished";

    public async Task<MatchView> ReadAsync(MatchProgress match, Guid playerId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var at = match.FinishedAt is { } finishedAt && finishedAt < now ? finishedAt : now;
        var moment = MatchTimeline.At(match.StartsAt, at);

        var boardData = await boards.GetAsync(match.MatchId, cancellationToken);
        var state = TurnRules.StateAt(boardData.ToSetup(), moment.Turn);
        var mine = match.IsChallenger(playerId) ? state.Challenger : state.Opponent;
        var rival = match.IsChallenger(playerId) ? state.Opponent : state.Challenger;

        // Todas las cartas visibles son de los dos decks, así que ya están en los datos fijos.
        var cards = boardData.CardsById();

        var rewardCard = match.RewardCardId is { } rewardCardId
            ? await matches.FindCardAsync(rewardCardId, cancellationToken)
            : null;

        var board = new MatchBoardView(
            match.IsFinished ? FinishedPhase : moment.Phase.ToString(),
            now,
            match.StartsAt,
            moment.Turn,
            GameRules.TotalTurns,
            (int)GameRules.TurnDuration.TotalSeconds,
            match.IsFinished ? null : moment.EndsAt,
            match.IsFinished ? 0 : (long)Math.Ceiling(moment.TimeLeft.TotalMilliseconds),
            LocationsView(boardData.Locations, moment.Turn, mine, rival, cards),
            new MyMatchSide(
                playerId,
                mine.Energy,
                mine.BaseEnergy,
                mine.LocationEnergy,
                CardsView(mine.Hand, cards),
                mine.Deck.Count,
                CardsView(mine.Graveyard, cards)),
            new RivalMatchSide(
                match.RivalOf(playerId),
                rival.Energy,
                rival.BaseEnergy,
                rival.LocationEnergy,
                rival.Hand.Count,
                rival.Deck.Count,
                CardsView(rival.Graveyard, cards)));

        return MatchView.From(match, playerId, rewardCard, board);
    }

    private static IReadOnlyList<MatchLocationView> LocationsView(
        IReadOnlyList<MatchLocationSnapshot> locations,
        int turn,
        PlayerState mine,
        PlayerState rival,
        IReadOnlyDictionary<int, MatchCardView> cards) =>
        locations
            .Select((location, index) =>
            {
                var rules = location.ToEngine();
                return new MatchLocationView(
                    index + 1,
                    location.LocationId,
                    location.Name,
                    location.Description,
                    location.ImageUrl,
                    location.ThumbnailUrl,
                    location.CardLimit,
                    location.EnergyMode,
                    location.EnergyAmount,
                    location.EffectType,
                    ParseParameters(location.EffectParameters),
                    location.RestrictedTurns,
                    rules.AllowsPlayingCards,
                    turn >= 1 && rules.IsRestrictedOn(turn),
                    CardsView(CardsAt(mine, index), cards),
                    CardsView(CardsAt(rival, index), cards));
            })
            .ToList();

    private static IReadOnlyList<int> CardsAt(PlayerState player, int locationIndex) =>
        locationIndex < player.CardsAtLocations.Count ? player.CardsAtLocations[locationIndex] : [];

    // Una carta que ya no esté en el catálogo se muestra solo con su id, en vez de romper el tablero.
    private static IReadOnlyList<MatchCardView> CardsView(
        IReadOnlyList<int> cardIds,
        IReadOnlyDictionary<int, MatchCardView> cards) =>
        cardIds
            .Select(cardId => cards.TryGetValue(cardId, out var card)
                ? card
                : new MatchCardView(cardId, string.Empty, $"Carta {cardId}", 0, 0, string.Empty, string.Empty, null, null, null))
            .ToList();

    // Los parámetros del efecto se devuelven como objeto JSON, igual que en LocationResponse.
    private static JsonElement? ParseParameters(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
