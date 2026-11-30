using System.Text.Json;

namespace PokeArena.Api.Modules.Matches.Application;

// EL TABLERO DE LA PARTIDA VISTO POR UNO DE SUS JUGADORES (US #129, módulo Partida).
//
// Regla de privacidad: ningún jugador ve el orden de ningún deck, ni siquiera del suyo. De su deck
// solo se informa cuántas cartas quedan. Del rival se ve cuántas cartas tiene en la mano, nunca
// cuáles. Por eso el jugador y el rival tienen tipos distintos: el del rival NO tiene mano.

// Una carta visible: de la mano del jugador, de una ubicación o de un cementerio.
public sealed record MatchCardView(
    int CardId,
    string Code,
    string Name,
    int Cost,
    int Power,
    string Type,
    string Rarity,
    string? ThumbnailUrl,
    string? AbilityTrigger,
    string? AbilityEffect);

// Una de las 3 ubicaciones, igual para los dos jugadores, con las cartas de cada lado.
// - AllowsPlayingCards: límite mayor que 0 y sin restricción en todos los turnos.
// - RestrictedThisTurn: en el turno en curso no se pueden jugar cartas aquí.
public sealed record MatchLocationView(
    int Position,
    int LocationId,
    string Name,
    string Description,
    string? ImageUrl,
    string? ThumbnailUrl,
    int CardLimit,
    string EnergyMode,
    int EnergyAmount,
    string? EffectType,
    JsonElement? EffectParameters,
    IReadOnlyList<int> RestrictedTurns,
    bool AllowsPlayingCards,
    bool RestrictedThisTurn,
    IReadOnlyList<MatchCardView> MyCards,
    IReadOnlyList<MatchCardView> RivalCards);

// Lo que el jugador ve de sí mismo: su energía, su mano y cuántas cartas le quedan en el deck.
public sealed record MyMatchSide(
    Guid PlayerId,
    int Energy,
    int BaseEnergy,
    int LocationEnergy,
    IReadOnlyList<MatchCardView> Hand,
    int DeckCount,
    IReadOnlyList<MatchCardView> Graveyard);

// Lo que el jugador ve del rival: cuántas cartas tiene en la mano y en el deck, nunca cuáles.
public sealed record RivalMatchSide(
    Guid PlayerId,
    int Energy,
    int BaseEnergy,
    int LocationEnergy,
    int HandCount,
    int DeckCount,
    IReadOnlyList<MatchCardView> Graveyard);

// El tablero completo en un momento.
// - Phase: Starting (cuenta regresiva), Playing (turno en curso), TurnsOver (pasaron los 6
//   turnos) o Finished (la partida terminó).
// - Turn: 0 durante la cuenta regresiva; si no, el turno en curso (1 a 6).
// - PhaseEndsAt y TimeLeftMilliseconds: cuándo termina la cuenta regresiva o el turno en curso, y
//   cuánto falta, medido con el reloj del servidor. La pantalla cuenta a partir de
//   TimeLeftMilliseconds para no depender del reloj del equipo del jugador.
public sealed record MatchBoardView(
    string Phase,
    DateTimeOffset ServerTime,
    DateTimeOffset StartsAt,
    int Turn,
    int TotalTurns,
    int TurnDurationSeconds,
    DateTimeOffset? PhaseEndsAt,
    long TimeLeftMilliseconds,
    IReadOnlyList<MatchLocationView> Locations,
    MyMatchSide Me,
    RivalMatchSide Rival);
