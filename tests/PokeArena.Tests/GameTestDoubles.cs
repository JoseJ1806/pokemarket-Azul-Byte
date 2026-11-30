using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.GameEngine;

namespace PokeArena.Tests;

// DOBLES DE PRUEBA del motor de juego y de Iniciar partida (US #129).

// AZAR CONTROLADO: devuelve los números encolados, en orden, y 0 cuando se acaban. Con todo en 0,
// la mezcla de Fisher-Yates no mueve nada: las ubicaciones salen en el orden del catálogo y los
// decks quedan como estaban. Calls cuenta cuántos números se pidieron.
public sealed class QueueGameRandom(params int[] numbers) : IGameRandom
{
    private readonly Queue<int> queue = new(numbers);

    public int Calls { get; private set; }

    public int Next(int maxExclusive)
    {
        Calls++;
        if (!queue.TryDequeue(out var value))
            return 0;
        if (value < 0 || value >= maxExclusive)
            throw new InvalidOperationException($"El número encolado {value} no está entre 0 y {maxExclusive - 1}.");
        return value;
    }
}

// AZAR REAL: el mismo generador criptográfico que usa la API en producción.
public sealed class SystemGameRandom : IGameRandom
{
    public int Next(int maxExclusive) => System.Security.Cryptography.RandomNumberGenerator.GetInt32(maxExclusive);
}

// RELOJ FIJO.
public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

// Ubicaciones de prueba, tal como las copia la partida.
public static class TestLocations
{
    public static MatchLocationSnapshot Playable(int id, int cardLimit = 4, int fixedEnergy = 0) =>
        new(id, $"Ubicación {id}", "Se pueden jugar cartas.", null, null, cardLimit, "Fija", fixedEnergy, null, null, []);

    public static MatchLocationSnapshot PerCard(int id, int energyPerCard) =>
        new(id, $"Ubicación {id}", "Energía por cartas.", null, null, 3, "PorCartas", energyPerCard, null, null, []);

    // Límite 0: no se pueden jugar cartas aquí.
    public static MatchLocationSnapshot WithoutRoom(int id, int fixedEnergy = 0) =>
        new(id, $"Ubicación {id}", "Límite 0.", null, null, 0, "Fija", fixedEnergy, null, null, []);

    // Restringida en los turnos indicados (por omisión, en los 6).
    public static MatchLocationSnapshot Restricted(int id, params int[] turns)
    {
        var restricted = turns.Length == 0 ? Enumerable.Range(1, GameRules.TotalTurns).ToArray() : turns;
        return new(
            id,
            $"Ubicación {id}",
            "Restricción por turno.",
            null,
            null,
            3,
            "Fija",
            0,
            "RestriccionPorTurno",
            $"{{\"turnos\":[{string.Join(",", restricted)}]}}",
            restricted);
    }
}
