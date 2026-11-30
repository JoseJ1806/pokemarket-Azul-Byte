namespace PokeArena.GameEngine;

// Modalidad de la energía extra de una ubicación.
// - Fixed: el monto fijo, al inicio de cada turno.
// - PerCard: el monto por cada carta propia en la ubicación, contadas al inicio del turno.
public enum LocationEnergyMode
{
    Fixed,
    PerCard,
}

// UNA UBICACIÓN tal como la usa el motor: solo lo que cambia las reglas de la partida.
//
// RestrictedTurns son los turnos en que no se pueden jugar cartas aquí (efecto Restricción por
// turno). Está vacío si la ubicación no tiene ese efecto.
public sealed record MatchLocation(
    int LocationId,
    int CardLimit,
    LocationEnergyMode EnergyMode,
    int EnergyAmount,
    IReadOnlyCollection<int> RestrictedTurns)
{
    // US #129: una ubicación permite jugar cartas si su límite es mayor que 0 y no está
    // restringida en todos los turnos, es decir, si le queda al menos un turno para jugar.
    public bool AllowsPlayingCards =>
        CardLimit > 0 && Enumerable.Range(1, GameRules.TotalTurns).Any(turn => !RestrictedTurns.Contains(turn));

    public bool IsRestrictedOn(int turn) => RestrictedTurns.Contains(turn);

    // Energía extra que da a un jugador al inicio de un turno: el monto fijo, o el monto por cada
    // carta propia que el jugador tiene en la ubicación en ese momento.
    public int ExtraEnergyFor(int ownCardsHere) =>
        EnergyMode == LocationEnergyMode.Fixed ? EnergyAmount : EnergyAmount * ownCardsHere;
}
