namespace PokeArena.GameEngine;

// ESTADO DE UN JUGADOR en un momento de la partida.
//
// - Hand: su mano, en el orden en que robó las cartas.
// - Deck: las cartas que le quedan por robar, en orden. NUNCA se muestra a ningún jugador: la API
//   solo informa cuántas quedan.
// - Graveyard: su cementerio, donde quedan sus cartas destruidas o descartadas. Empieza vacío.
// - CardsAtLocations: sus cartas en cada ubicación, en el orden del tablero. Siguen vacías hasta
//   que exista jugar cartas, pero ya cuentan para la energía por cartas.
// - Energy = BaseEnergy + LocationEnergy: la energía del turno. No se acumula entre turnos.
public sealed record PlayerState(
    IReadOnlyList<int> Hand,
    IReadOnlyList<int> Deck,
    IReadOnlyList<int> Graveyard,
    IReadOnlyList<IReadOnlyList<int>> CardsAtLocations,
    int BaseEnergy,
    int LocationEnergy)
{
    public int Energy => BaseEnergy + LocationEnergy;
}

// ESTADO DE LA PARTIDA al inicio de un turno. Turn = 0 es antes del turno 1 (la cuenta
// regresiva): cada jugador ya tiene su mano inicial, pero todavía no recibe energía.
public sealed record MatchState(int Turn, PlayerState Challenger, PlayerState Opponent);
