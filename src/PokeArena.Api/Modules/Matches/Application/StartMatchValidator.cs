using PokeArena.Api.Shared;

namespace PokeArena.Api.Modules.Matches.Application;

// StartMatchCommand con los datos de entrada ya validados.
public sealed record ValidStartMatchRequest(
    string IdempotencyKey,
    Guid ChallengerPlayerId,
    Guid ChallengerDeckId,
    Guid OpponentPlayerId,
    Guid OpponentDeckId);

// VALIDACIONES DE INICIAR LA PARTIDA (US #129), separadas del flujo de StartMatchUseCase, igual
// que CreateCardValidator y MatchmakingValidator.
//
// Revisa el comando sin tocar la base de datos y devuelve el primer error, en el mismo orden de
// siempre. Lo que depende de datos guardados (que el deck sea del jugador, RN-14, que existan los
// jugadores) sigue en el caso de uso.
public static class StartMatchValidator
{
    // Mismo límite que la columna matches.IdempotencyKey.
    public const int MaxIdempotencyKeyLength = 200;

    public static Validated<ValidStartMatchRequest> Validate(StartMatchCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.IdempotencyKey))
            return Validated<ValidStartMatchRequest>.Invalid(
                "missing-idempotency-key",
                "Se requiere una llave de idempotencia para crear la partida.",
                "idempotencyKey");
        if (command.IdempotencyKey.Length > MaxIdempotencyKeyLength)
            return Validated<ValidStartMatchRequest>.Invalid(
                "invalid-idempotency-key",
                $"La llave de idempotencia no puede superar {MaxIdempotencyKeyLength} caracteres.",
                "idempotencyKey");
        if (command.ChallengerPlayerId == Guid.Empty)
            return Validated<ValidStartMatchRequest>.Invalid(
                "invalid-player", "El jugador desafiante no es válido.", "challengerPlayerId");
        if (command.OpponentPlayerId == Guid.Empty)
            return Validated<ValidStartMatchRequest>.Invalid(
                "invalid-player", "El rival no es válido.", "opponentPlayerId");
        if (command.OpponentPlayerId == command.ChallengerPlayerId)
            return Validated<ValidStartMatchRequest>.Invalid(
                "invalid-opponent", "Un jugador no puede iniciar una partida contra sí mismo.", "opponentPlayerId");
        if (command.ChallengerDeckId == Guid.Empty)
            return Validated<ValidStartMatchRequest>.Invalid(
                "deck-required", "Falta el deck del desafiante.", "challengerDeckId");
        if (command.OpponentDeckId == Guid.Empty)
            return Validated<ValidStartMatchRequest>.Invalid(
                "deck-required", "Falta el deck del rival.", "opponentDeckId");

        return Validated<ValidStartMatchRequest>.Valid(new ValidStartMatchRequest(
            command.IdempotencyKey,
            command.ChallengerPlayerId,
            command.ChallengerDeckId,
            command.OpponentPlayerId,
            command.OpponentDeckId));
    }
}
