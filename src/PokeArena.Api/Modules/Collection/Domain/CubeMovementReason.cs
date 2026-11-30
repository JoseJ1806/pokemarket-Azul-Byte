namespace PokeArena.Api.Modules.Collection.Domain;

// MOTIVO de un movimiento de cubos: por qué cambió el saldo del jugador.
//
// Se guarda como TEXTO, por la misma razón que CopyOrigin. Los movimientos de compras
// (Fase 2) se agregarán aquí cuando exista su historia.
public enum CubeMovementReason
{
    // Los 1.000 cubos de la entrega inicial. Es el primer movimiento del historial.
    InitialGrant,

    // US #136: el ganador de una partida clasificatoria recibe la apuesta vigente (+4 u +8).
    MatchStakeWon,

    // US #136: el perdedor pierde la apuesta vigente (-4 o -8).
    MatchStakeLost,

    // US #136: 20 cubos en lugar de la carta de recompensa (no había cartas de la rareza
    // sorteada o el ganador ya tenía la carta).
    MatchRewardCubes,
}
