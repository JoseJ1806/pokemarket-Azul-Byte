namespace PokeArena.GameEngine;

// Por qué no se pudo preparar la partida: un código estable y un mensaje para el jugador.
public sealed record MatchProblem(string Code, string Message);

// Resultado de preparar una partida: la preparación, o el problema que lo impidió.
public sealed record MatchPreparation(MatchSetup? Setup, MatchProblem? Problem)
{
    public static MatchPreparation Ready(MatchSetup setup) => new(setup, null);

    public static MatchPreparation Failed(MatchProblem problem) => new(null, problem);
}

// PUERTO DEL MOTOR DE JUEGO para el módulo Partida de la API.
public interface IGameEngine
{
    // Prepara una partida nueva (US #129): elige 3 ubicaciones distintas del catálogo con al menos 2
    // que permitan jugar cartas, y baraja el deck de cada jugador. No guarda nada: la API guarda la
    // preparación junto con la partida, en una sola transacción.
    MatchPreparation Prepare(
        IReadOnlyCollection<int> challengerDeck,
        IReadOnlyCollection<int> opponentDeck,
        IReadOnlyCollection<MatchLocation> locationCatalog);
}

// MOTOR DE JUEGO. Reemplaza a InitialMatchGameEngine, que solo copiaba los decks.
//
// El azar llega por IGameRandom: en la API es el generador criptográfico del servidor. Primero se
// eligen las ubicaciones; si el catálogo no alcanza, no se baraja nada y se devuelve la causa.
public sealed class MatchEngine(IGameRandom random) : IGameEngine
{
    public MatchPreparation Prepare(
        IReadOnlyCollection<int> challengerDeck,
        IReadOnlyCollection<int> opponentDeck,
        IReadOnlyCollection<MatchLocation> locationCatalog)
    {
        if (challengerDeck.Count == 0 || opponentDeck.Count == 0)
            throw new ArgumentException("Los dos decks deben tener cartas.");

        var selection = LocationSelector.Select(locationCatalog, random);
        if (selection.Problem is { } problem)
            return MatchPreparation.Failed(problem);

        return MatchPreparation.Ready(new MatchSetup(
            selection.Locations,
            DeckShuffler.Shuffle(challengerDeck, random),
            DeckShuffler.Shuffle(opponentDeck, random)));
    }
}
