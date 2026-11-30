namespace PokeArena.GameEngine;

// LA PREPARACIÓN DE UNA PARTIDA (US #129): todo lo que se decide al azar al crearla.
//
// - Locations: las 3 ubicaciones, en el orden en que se ven en el tablero.
// - ChallengerDeckOrder y OpponentDeckOrder: el deck de cada jugador ya barajado. Las 3 primeras
//   cartas son la mano inicial; las demás se roban en ese orden.
//
// La partida guarda esto tal cual. Con la preparación y las reglas del motor (TurnRules), la
// repetición reproduce la partida exactamente: después de la preparación no queda nada al azar.
public sealed record MatchSetup(
    IReadOnlyList<MatchLocation> Locations,
    IReadOnlyList<int> ChallengerDeckOrder,
    IReadOnlyList<int> OpponentDeckOrder);
