namespace PokeArena.Api.Modules.Matches.Domain;

// EXCEPCIONES DEL DOMINIO DE LA PARTIDA (módulo Partida).
//
// Igual que en el emparejamiento, los rechazos de negocio NO son excepciones: los casos de uso
// revisan antes y devuelven un DomainError. Estas excepciones marcan lo que nunca debería pasar si
// el caso de uso hizo su trabajo, y cada una tiene un tipo propio para que el log diga qué fue.

// La preparación que llegó del motor no sirve para crear la partida (US #129): faltan ubicaciones,
// están repetidas o un deck barajado no tiene las cartas del deck. La partida no se crea, nunca
// con datos parciales. StartMatchUseCase la convierte en el rechazo invalid-match-state.
// Hereda de ArgumentException porque son los argumentos de Match.Create los que no sirven.
public sealed class MatchPreparationException(string message, string paramName)
    : ArgumentException(message, paramName);

// Transición no permitida de una partida (RNF-INT-05): terminar una partida que ya terminó o que
// el jugador no juega. SurrenderMatchUseCase lo revisa antes, con la partida bloqueada, así que
// si llega a lanzarse es un error de programación: va al manejador global (ADR-008).
public sealed class MatchStateException(Guid matchId, string message)
    : InvalidOperationException(message)
{
    public Guid MatchId { get; } = matchId;
}
