using PokeArena.Api.Shared;

namespace PokeArena.Api.Modules.Matchmaking.Application;

// El jugador de la sesión, ya leído del token.
public sealed record ValidPlayer(Guid PlayerId);

// Buscar partida con los datos de entrada ya validados.
public sealed record ValidSearchRequest(Guid PlayerId, Guid DeckId);

// VALIDACIONES DE ENTRADA DEL EMPAREJAMIENTO (US #127 y #128), separadas del flujo de los casos
// de uso, igual que CreateCardValidator y CreateLocationValidator.
//
// Solo revisan lo que llega en la solicitud y no tocan la base de datos. Las reglas que necesitan
// datos guardados (que el deck sea del jugador, RN-14, los cubos, la partida activa y la búsqueda
// abierta) siguen en los casos de uso, porque dependen de lo que hay en la base.
public static class MatchmakingValidator
{
    // El claim "sub" del token debe ser el id (GUID) de un jugador.
    public static Validated<ValidPlayer> Player(string? subject) =>
        Guid.TryParse(subject, out var playerId) && playerId != Guid.Empty
            ? Validated<ValidPlayer>.Valid(new ValidPlayer(playerId))
            : Validated<ValidPlayer>.Invalid(MatchmakingErrors.NotAPlayer());

    // Buscar partida: el jugador y el deck con el que quiere jugar (#127: "Buscar partida sin
    // indicar un deck es rechazado indicando que debe seleccionar uno").
    public static Validated<ValidSearchRequest> Search(SearchMatchCommand command)
    {
        var player = Player(command.Subject);
        if (player.Error is { } error)
            return Validated<ValidSearchRequest>.Invalid(error);

        if (command.DeckId is not { } deckId || deckId == Guid.Empty)
            return Validated<ValidSearchRequest>.Invalid(
                "deck-required",
                "Debes seleccionar uno de tus decks para buscar partida.",
                "deckId");

        return Validated<ValidSearchRequest>.Valid(new ValidSearchRequest(player.Value!.PlayerId, deckId));
    }
}
