namespace PokeArena.Api.Modules.Matches.Domain;

// RECOMPENSAS Y CASTIGOS DE UNA PARTIDA CLASIFICATORIA (US #136, módulo Partida, dominio).
//
// - Cubos: el ganador recibe la apuesta vigente (4 u 8) y el perdedor la pierde.
// - Elo: 3 puntos por victoria, 1 por empate y 0 por derrota.
// - Carta: el ganador recibe una carta elegida por el servidor según las probabilidades
//   publicadas por rareza. Si no hay cartas de la rareza sorteada en el catálogo, o si el
//   ganador ya tiene la carta sorteada, recibe 20 cubos en su lugar.
//
// Hoy todas las partidas son clasificatorias: las crea el emparejamiento clasificatorio. Las
// partidas de torneo y contra el bot (#147, #140) no darán recompensas cuando existan.
public static class MatchRewardRules
{
    public const int EloForWin = 3;
    public const int EloForDraw = 1;
    public const int EloForLoss = 0;

    // Cubos que recibe el ganador cuando no se le puede dar la carta sorteada.
    public const int CubesInsteadOfCard = 20;

    // Probabilidades publicadas, en puntos sobre 100: Común 60 %, Poco común 25 %, Rara 12 %
    // y Legendaria 3 %. Los nombres son los mismos de CardRules.Rarities (Catálogo); una prueba
    // comprueba que no se separen.
    public static readonly IReadOnlyList<RarityWeight> RarityWeights =
    [
        new("Común", 60),
        new("Poco común", 25),
        new("Rara", 12),
        new("Legendaria", 3),
    ];

    public const int TotalWeight = 100;

    // PASO 1 DEL SORTEO: la rareza que corresponde a un número al azar entre 0 y 99.
    // 0 a 59 es Común, 60 a 84 Poco común, 85 a 96 Rara y 97 a 99 Legendaria.
    public static string RarityFor(int roll)
    {
        if (roll is < 0 or >= TotalWeight)
            throw new ArgumentOutOfRangeException(nameof(roll), roll, $"Debe estar entre 0 y {TotalWeight - 1}.");

        var limit = 0;
        foreach (var rarity in RarityWeights)
        {
            limit += rarity.Weight;
            if (roll < limit)
                return rarity.Rarity;
        }

        throw new InvalidOperationException("Las probabilidades no suman 100.");
    }
}

public sealed record RarityWeight(string Rarity, int Weight);

// Lo que recibe el ganador además de la apuesta: una carta o, en su lugar, 20 cubos.
public sealed record WinnerReward(int? CardId, int Cubes)
{
    public static WinnerReward Card(int cardId) => new(cardId, 0);

    public static WinnerReward CubesInstead() => new(null, MatchRewardRules.CubesInsteadOfCard);
}

public enum MatchOutcome
{
    Won,
    Lost,
    Draw,
}

// Lo que cambia para UN jugador al terminar la partida. Elo, cubos y carta se aplican juntos,
// en una sola transacción, o no se aplican (#136).
// StakeCubes lleva signo: +4 para el ganador y -4 para el perdedor.
public sealed record PlayerSettlement(
    Guid PlayerId,
    MatchOutcome Outcome,
    int EloChange,
    int StakeCubes,
    int RewardCubes,
    int? RewardCardId);
