namespace PokeArena.GameEngine;

// Fase de una partida en curso.
// - Starting:  la cuenta regresiva; todavía no empieza el turno 1.
// - Playing:   un turno está en curso.
// - TurnsOver: ya pasaron los 6 turnos.
public enum MatchPhase
{
    Starting,
    Playing,
    TurnsOver,
}

// UN MOMENTO de la partida.
// - Turn: 0 durante la cuenta regresiva, el turno en curso, o 6 cuando ya pasaron todos.
// - EndsAt: cuándo termina la fase actual (la cuenta regresiva o el turno); null en TurnsOver.
// - TimeLeft: cuánto falta para EndsAt.
public sealed record MatchMoment(MatchPhase Phase, int Turn, DateTimeOffset? EndsAt, TimeSpan TimeLeft);

// LÍNEA DE TIEMPO DE LA PARTIDA (US #129).
//
// El turno 1 empieza en startsAt (la creación más la cuenta regresiva) y cada turno dura 30
// segundos. El turno en curso se deduce de la hora: no hace falta un proceso aparte que avance los
// turnos, y cualquier instancia de la API da la misma respuesta para la misma hora.
public static class MatchTimeline
{
    public static MatchMoment At(DateTimeOffset startsAt, DateTimeOffset now)
    {
        if (now < startsAt)
            return new MatchMoment(MatchPhase.Starting, 0, startsAt, startsAt - now);

        var finishedTurns = (now - startsAt).Ticks / GameRules.TurnDuration.Ticks;
        if (finishedTurns >= GameRules.TotalTurns)
            return new MatchMoment(MatchPhase.TurnsOver, GameRules.TotalTurns, null, TimeSpan.Zero);

        var turn = (int)finishedTurns + 1;
        var endsAt = startsAt + GameRules.TurnDuration * turn;
        return new MatchMoment(MatchPhase.Playing, turn, endsAt, endsAt - now);
    }
}
