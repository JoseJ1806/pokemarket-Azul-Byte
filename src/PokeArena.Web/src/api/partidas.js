// LLAMADAS A LA API DE LA PARTIDA (US #135 Terminar partida y #136 Asignar recompensas).
//
// Igual que emparejamiento.js: cada función es una llamada a un endpoint y todas pasan por
// pedir() de clienteApi.js. El jugador NUNCA se envía: la API lo saca del token.
//
// Las dos devuelven la partida vista por el jugador:
// { matchId, status, stake, rivalPlayerId, finishReason, finishedAt, outcome, eloChange,
//   stakeCubes, rewardCubes, rewardCard }
// status es "Created" (en curso) o "Finished". outcome es "Won", "Lost" o null (en curso).
// rewardCard es { cardId, name, rarity, thumbnailUrl } o null.

import { pedir } from "./clienteApi.js";

// GET /api/me/matches/{matchId}
// Estado de la partida. Mientras sigue en curso, la pantalla lo consulta cada pocos segundos
// para enterarse si el rival se rindió.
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
