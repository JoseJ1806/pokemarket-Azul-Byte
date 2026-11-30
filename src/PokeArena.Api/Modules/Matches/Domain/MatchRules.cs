namespace PokeArena.Api.Modules.Matches.Domain;

// REGLAS DE LA PARTIDA (módulo Partida, capa de dominio).
//
// RN-14: cada jugador entra con un deck de exactamente 12 cartas distintas de su colección.
// Es el mismo valor que DeckRules.Size (Colección) y MatchmakingRules.DeckSize
// (Emparejamiento). Cada módulo lo declara para no depender del dominio de otro.
public static class MatchRules
{
    public const int DeckSize = 12;

    // Estados de la partida. Se guardan como texto en matches.Status.
    public const string CreatedStatus = "Created";
    public const string FinishedStatus = "Finished";

    // Apuesta con la que empieza toda partida clasificatoria (#134). Dynamax la subirá a 8
    // cuando exista; mientras tanto la apuesta vigente siempre es 4.
    public const int InitialStake = 4;

    // Causa del término cuando un jugador se rinde. Es el Run de #134: termina la partida de
    // inmediato, quien se rinde pierde la apuesta vigente y el rival gana.
    public const string SurrenderReason = "Surrender";

    // Motivo por el que un deck no sirve para la partida, o null si sirve.
    // cardCount: cartas del deck; distinctCount: cartas distintas; ownedCount: cuántas de las
    // distintas siguen en la colección del jugador.
    public static string? DeckProblem(int cardCount, int distinctCount, int ownedCount)
    {
        if (cardCount != DeckSize)
            return $"debe tener exactamente {DeckSize} cartas y tiene {cardCount}.";
        if (distinctCount != cardCount)
            return "tiene cartas repetidas.";
        if (ownedCount < distinctCount)
            return "tiene cartas que ya no están en la colección del jugador.";
        return null;
    }
}
