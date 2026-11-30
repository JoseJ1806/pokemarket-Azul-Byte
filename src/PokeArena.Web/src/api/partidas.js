// LLAMADAS A LA API DE LA PARTIDA (US #129 Iniciar partida, #135 Terminar partida y #136
// Asignar recompensas).
//
// Igual que emparejamiento.js: cada función es una llamada a un endpoint y todas pasan por
// pedir() de clienteApi.js. El jugador NUNCA se envía: la API lo saca del token.
//
// Las dos devuelven la partida vista por el jugador:
// { matchId, status, stake, rivalPlayerId, finishReason, finishedAt, outcome, eloChange,
//   stakeCubes, rewardCubes, rewardCard,
//   phase, serverTime, startsAt, turn, totalTurns, turnDurationSeconds, phaseEndsAt,
//   timeLeftMilliseconds, locations, me, rival }
//
// Resultado: status es "Created" (en curso) o "Finished". outcome es "Won", "Lost" o null (en
// curso). rewardCard es { cardId, name, rarity, thumbnailUrl } o null.
//
// Tablero (US #129):
// - phase: "Starting" (cuenta regresiva de 5 s), "Playing" (turno en curso), "TurnsOver" (pasaron
//   los 6 turnos) o "Finished".
// - turn: 0 durante la cuenta regresiva; si no, el turno en curso (1 a 6).
// - timeLeftMilliseconds: lo que falta para que termine la cuenta regresiva o el turno, según el
//   reloj del servidor. La pantalla cuenta desde aquí y no con el reloj del equipo.
// - locations: las 3 ubicaciones, iguales para los dos jugadores: { position, locationId, name,
//   description, imageUrl, thumbnailUrl, cardLimit, energyMode, energyAmount, effectType,
//   effectParameters, restrictedTurns, allowsPlayingCards, restrictedThisTurn, myCards, rivalCards }.
// - me: { playerId, energy, baseEnergy, locationEnergy, hand, deckCount, graveyard }. Del deck
//   solo llega cuántas cartas quedan: su orden es secreto, también para su dueño.
// - rival: { playerId, energy, baseEnergy, locationEnergy, handCount, deckCount, graveyard }. De
//   la mano del rival solo llega cuántas cartas tiene.
// - Cada carta: { cardId, code, name, cost, power, type, rarity, thumbnailUrl, abilityTrigger,
//   abilityEffect }.

import { pedir } from "./clienteApi.js";

// GET /api/me/matches/{matchId}
// Estado de la partida. Mientras sigue en curso, la vista de juego lo consulta cada pocos
// segundos (turno nuevo, el rival se rindió...).
export async function obtenerPartida(matchId) {
  const { cuerpo } = await pedir(`/api/me/matches/${encodeURIComponent(matchId)}`);
  return cuerpo;
}

// POST /api/me/matches/{matchId}/surrender
// Rendirse: el primero que se rinde pierde la apuesta y el rival gana con sus recompensas.
// Errores con 'codigo': match-not-found, match-already-finished (el rival se rindió antes).
export async function rendirse(matchId) {
  const { cuerpo } = await pedir(`/api/me/matches/${encodeURIComponent(matchId)}/surrender`, {
    method: "POST",
  });
  return cuerpo;
}
