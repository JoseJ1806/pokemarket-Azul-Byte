namespace PokeArena.GameEngine;

// REGLAS FIJAS DE LA PARTIDA (motor de juego, US #129 Iniciar partida).
//
// Todos los números de la historia están en un solo lugar para que el motor, la API, las pruebas
// y la pantalla usen los mismos valores. El motor no depende de la API, de la base de datos ni de
// HTTP: solo de estas reglas y del azar que recibe (IGameRandom).
public static class GameRules
{
    // Tres ubicaciones distintas por partida; al menos 2 deben permitir jugar cartas.
    public const int LocationsPerMatch = 3;
    public const int MinPlayableLocations = 2;

    // Seis turnos de 30 segundos.
    public const int TotalTurns = 6;
    public static readonly TimeSpan TurnDuration = TimeSpan.FromSeconds(30);

    // Cuenta regresiva entre "partida encontrada" y el inicio del turno 1 (decisión del equipo).
    // Da tiempo a que los dos jugadores lleguen a la vista de juego antes de que corra el turno, y
    // como es la misma hora para los dos, el turno 1 empieza para ambos en el mismo momento.
    public static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(5);

    // Mano inicial y máximo de cartas en la mano: con 7, el jugador no roba.
    public const int InitialHandSize = 3;
    public const int MaxHandSize = 7;

    // Energía base: arranca en 2 y suma 1 por turno (2, 3, 4, 5, 6 y 7 en los turnos 1 a 6).
    public const int FirstTurnEnergy = 2;

    public static int BaseEnergyFor(int turn)
    {
        if (turn is < 1 or > TotalTurns)
            throw new ArgumentOutOfRangeException(nameof(turn), turn, $"El turno debe estar entre 1 y {TotalTurns}.");

        return FirstTurnEnergy + (turn - 1);
    }
}
