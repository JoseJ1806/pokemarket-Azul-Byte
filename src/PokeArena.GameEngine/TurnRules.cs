namespace PokeArena.GameEngine;

// REGLAS DEL INICIO DE CADA TURNO (US #129).
//
// StateAt calcula el estado de la partida al inicio de un turno a partir de su preparación:
// 1. Mano inicial: las 3 primeras cartas del deck barajado. El cementerio empieza vacío.
// 2. Al inicio de cada turno, incluido el 1, cada jugador:
//    a. roba la siguiente carta de su deck, salvo que ya tenga 7 en la mano;
//    b. recibe la energía del turno: la base (2 en el turno 1 y 1 más por turno) más la extra de
//       cada ubicación según su configuración: el monto fijo, o el monto por cada carta propia en
//       la ubicación contada al inicio del turno. La energía que no se usó se pierde: la del turno
//       nuevo se calcula de cero.
//
// Es determinista: la misma preparación da siempre el mismo estado. Por eso la partida solo guarda
// la preparación, y la repetición la reproduce exactamente.
public static class TurnRules
{
    public static MatchState StateAt(MatchSetup setup, int turn)
    {
        if (turn is < 0 or > GameRules.TotalTurns)
            throw new ArgumentOutOfRangeException(nameof(turn), turn, $"El turno debe estar entre 0 y {GameRules.TotalTurns}.");

        var challenger = Deal(setup.ChallengerDeckOrder, setup.Locations.Count);
        var opponent = Deal(setup.OpponentDeckOrder, setup.Locations.Count);

        for (var current = 1; current <= turn; current++)
        {
            challenger = StartTurn(challenger, current, setup.Locations);
            opponent = StartTurn(opponent, current, setup.Locations);
        }

        return new MatchState(turn, challenger, opponent);
    }

    // Mano inicial: las primeras cartas del deck barajado. Sin energía hasta el turno 1.
    public static PlayerState Deal(IReadOnlyList<int> deckOrder, int locationCount)
    {
        var handSize = Math.Min(GameRules.InitialHandSize, deckOrder.Count);
        var emptyLocations = Enumerable.Range(0, locationCount)
            .Select(_ => (IReadOnlyList<int>)Array.Empty<int>())
            .ToArray();

        return new PlayerState(
            deckOrder.Take(handSize).ToArray(),
            deckOrder.Skip(handSize).ToArray(),
            Array.Empty<int>(),
            emptyLocations,
            BaseEnergy: 0,
            LocationEnergy: 0);
    }

    // Inicio de un turno para un jugador: roba (si tiene menos de 7) y recibe la energía del turno.
    public static PlayerState StartTurn(PlayerState player, int turn, IReadOnlyList<MatchLocation> locations)
    {
        var hand = player.Hand;
        var deck = player.Deck;
        if (hand.Count < GameRules.MaxHandSize && deck.Count > 0)
        {
            hand = hand.Append(deck[0]).ToArray();
            deck = deck.Skip(1).ToArray();
        }

        // Las cartas propias de cada ubicación se cuentan ahora, al inicio del turno.
        var locationEnergy = 0;
        for (var index = 0; index < locations.Count; index++)
            locationEnergy += locations[index].ExtraEnergyFor(player.CardsAtLocations[index].Count);

        return player with
        {
            Hand = hand,
            Deck = deck,
            BaseEnergy = GameRules.BaseEnergyFor(turn),
            LocationEnergy = locationEnergy,
        };
    }
}
