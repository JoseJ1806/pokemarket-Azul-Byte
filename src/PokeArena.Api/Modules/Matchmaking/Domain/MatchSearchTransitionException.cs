namespace PokeArena.Api.Modules.Matchmaking.Domain;

// TRANSICIÓN NO PERMITIDA de una búsqueda (RNF-INT-05, módulo Emparejamiento, dominio).
//
// La búsqueda sigue el modelo de estados de la V3: Waiting → Pairing → MatchFound, y Waiting →
// Cancelled o Expired. Los casos de uso revisan el estado ANTES de pedir una transición, así que
// esta excepción no es un rechazo de negocio: indica un error de programación o una carrera que
// se saltó el candado. No se atrapa en el módulo: llega al manejador global (ADR-008), que la
// registra una vez como Error con el identificador de correlación y responde 500 sin detalles.
//
// Hereda de InvalidOperationException para que el código que ya la esperaba como tal siga igual.
public sealed class MatchSearchTransitionException(
    Guid searchId,
    MatchSearchStatus from,
    string action)
    : InvalidOperationException($"No se puede {action} la búsqueda {searchId} en estado {from}.")
{
    public Guid SearchId { get; } = searchId;

    public MatchSearchStatus From { get; } = from;

    public string Action { get; } = action;
}
