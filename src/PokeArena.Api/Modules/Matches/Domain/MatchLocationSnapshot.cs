using PokeArena.GameEngine;

namespace PokeArena.Api.Modules.Matches.Domain;

// UNA UBICACIÓN DE LA PARTIDA, copiada del catálogo al crearla (US #129, módulo Partida).
//
// Se copia completa y no solo su id: el tablero, la energía extra y la repetición usan siempre
// estos valores, aunque el catálogo cambie después. Así la repetición reproduce la partida
// exactamente.
//
// RestrictedTurns son los turnos del efecto Restricción por turno (vacío si no tiene ese efecto).
// Con ellos y CardLimit el motor sabe si la ubicación permite jugar cartas.
public sealed record MatchLocationSnapshot(
    int LocationId,
    string Name,
    string Description,
    string? ImageUrl,
    string? ThumbnailUrl,
    int CardLimit,
    string EnergyMode,
    int EnergyAmount,
    string? EffectType,
    string? EffectParameters,
    IReadOnlyList<int> RestrictedTurns)
{
    // Mismo texto que LocationRules.EnergyModePerCard (módulo Ubicaciones). Cada módulo declara
    // sus valores para no depender del dominio de otro.
    public const string PerCardEnergyMode = "PorCartas";

    // La ubicación tal como la usa el motor de juego: solo lo que cambia las reglas.
    public MatchLocation ToEngine() =>
        new(
            LocationId,
            CardLimit,
            EnergyMode == PerCardEnergyMode ? LocationEnergyMode.PerCard : LocationEnergyMode.Fixed,
            EnergyAmount,
            RestrictedTurns);
}
