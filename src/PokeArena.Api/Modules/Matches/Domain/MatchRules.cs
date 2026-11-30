namespace PokeArena.Api.Modules.Matches.Domain;

// REGLAS PARA INICIAR UNA PARTIDA (módulo Partida, capa de dominio).
//
// RN-14: cada jugador entra con un deck de exactamente 12 cartas distintas de su colección.
// Es el mismo valor que DeckRules.Size (Colección) y MatchmakingRules.DeckSize
// (Emparejamiento). Cada módulo lo declara para no depender del dominio de otro.
public static class MatchRules
{
    public const int DeckSize = 12;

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
