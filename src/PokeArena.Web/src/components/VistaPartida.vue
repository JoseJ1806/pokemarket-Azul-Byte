<script setup>
// VISTA DE JUEGO (Sprint 3, US #129 Iniciar partida; Rendirse viene de #135 y #136).
//
// Qué muestra, según la fase que informa la API (GET /api/me/matches/{id}):
// - Starting:  la cuenta regresiva de 5 segundos antes del turno 1.
// - Playing:   el tablero: el turno (de 6) y su tiempo (30 s), las 3 ubicaciones (las mismas para
//              los dos jugadores), la energía del turno, la mano, cuántas cartas quedan en el deck,
//              el cementerio y lo que se ve del rival (cuántas cartas tiene, nunca cuáles). Aquí
//              está el botón Rendirse.
// - TurnsOver: pasaron los 6 turnos. Decidir quién gana llegará con su funcionalidad; mientras
//              tanto se puede rendir.
// - Finished:  el resultado (ganaste o perdiste) con lo que cambió.
//
// Dónde están las reglas: todas en la API. La pantalla no calcula manos, energía ni turnos:
// muestra lo que responde la API. Solo descuenta los segundos entre una consulta y otra, a partir
// del tiempo restante que manda la API (timeLeftMilliseconds). Así no depende del reloj de este
// equipo, que puede estar adelantado o atrasado respecto del servidor, y los dos jugadores ven
// empezar el turno al mismo tiempo.
//
// Cada pocos segundos vuelve a consultar la partida (por ejemplo, para enterarse si el rival se
// rindió) y, cuando el contador llega a 0, consulta de inmediato para mostrar el turno siguiente.

import { computed, onMounted, onUnmounted, ref } from "vue";
import { obtenerPartida, rendirse } from "../api/partidas.js";
import CartaVista from "./CartaVista.vue";
import UbicacionTablero from "./UbicacionTablero.vue";

const props = defineProps({
  matchId: { type: String, required: true },
  // Cada cuántos segundos consultar la partida (la API lo manda con la búsqueda).
  intervaloSegundos: { type: Number, default: 2 },
});

// - estado: cada vez que cambia el estado de la partida ("Created" o "Finished").
// - partida-terminada: una sola vez, cuando la partida termina (para refrescar cubos y Elo).
const emit = defineEmits(["estado", "partida-terminada"]);

const partida = ref(null);
const error = ref("");
const confirmandoRendicion = ref(false);
const rindiendo = ref(false);

// CONTADOR LOCAL. 'plazo' es el instante (en el reloj de performance.now, que no se ve afectado si
// cambia la hora del equipo) en que termina la fase actual según la última respuesta. 'ahora'
// avanza 4 veces por segundo para redibujar el contador.
const plazo = ref(0);
const ahora = ref(performance.now());
let reloj = null;
let consultas = null;
let pidiendo = false;
let consultarOtraVez = false;
let ultimoEstado = null;
let terminadaAvisada = false;
// Fase y turno cuyo final ya pidió una consulta inmediata (para pedirla una sola vez).
let finPedido = "";

const fase = computed(() => partida.value?.phase ?? "");
const enTablero = computed(() => fase.value === "Playing" || fase.value === "TurnsOver");
const restanteMs = computed(() => Math.max(0, plazo.value - ahora.value));
const segundosRestantes = computed(() => Math.ceil(restanteMs.value / 1000));
const porcentajeTurno = computed(() => {
  const total = (partida.value?.turnDurationSeconds ?? 30) * 1000;
  return Math.min(100, (restanteMs.value / total) * 100);
});

function conSigno(numero) {
  return numero < 0 ? `${numero}` : `+${numero}`;
}

// Texto de la habilidad para el globo de ayuda de la carta.
function textoHabilidad(carta) {
  const partes = [carta.abilityTrigger, carta.abilityEffect].filter(Boolean);
  return partes.length ? `Habilidad: ${partes.join(": ")}` : "Sin habilidad";
}

function mostrar(nueva) {
  // Una partida terminada no vuelve a estar en curso: si llega tarde una consulta hecha antes de
  // rendirse, se ignora.
  if (partida.value?.status === "Finished" && nueva.status !== "Finished") return;

  partida.value = nueva;
  error.value = "";
  plazo.value = performance.now() + (nueva.timeLeftMilliseconds ?? 0);
  ahora.value = performance.now();

  if (nueva.status !== ultimoEstado) {
    ultimoEstado = nueva.status;
    emit("estado", nueva.status);
  }

  if (nueva.status === "Finished") {
    detener();
    confirmandoRendicion.value = false;
    if (!terminadaAvisada) {
      terminadaAvisada = true;
      emit("partida-terminada");
    }
  }
}

// Una consulta a la vez, para que las respuestas lleguen en orden. Si se pide otra mientras hay
// una en camino, se hace apenas termine.
async function consultar() {
  if (pidiendo) {
    consultarOtraVez = true;
    return;
  }
  pidiendo = true;
  try {
    mostrar(await obtenerPartida(props.matchId));
  } catch (e) {
    // Un fallo de red no termina la partida: se vuelve a intentar en la próxima consulta.
    error.value = `${e.message} Se vuelve a intentar en unos segundos.`;
  } finally {
    pidiendo = false;
    if (consultarOtraVez && partida.value?.status !== "Finished") {
      consultarOtraVez = false;
      consultar();
    }
  }
}

function tic() {
  ahora.value = performance.now();
  const p = partida.value;
  if (!p || (p.phase !== "Starting" && p.phase !== "Playing")) return;

  // Terminó la cuenta regresiva o el turno: se pide de inmediato lo que sigue.
  const clave = `${p.phase}-${p.turn}`;
  if (restanteMs.value === 0 && finPedido !== clave) {
    finPedido = clave;
    consultar();
  }
}

function detener() {
  if (consultas) clearInterval(consultas);
  if (reloj) clearInterval(reloj);
  consultas = null;
  reloj = null;
}

async function confirmarRendicion() {
  rindiendo.value = true;
  error.value = "";
  try {
    mostrar(await rendirse(props.matchId));
  } catch (e) {
    // Por ejemplo, el rival se rindió primero (409): se muestra el resultado actualizado.
    error.value = e.message;
    await consultar();
  } finally {
    rindiendo.value = false;
    confirmandoRendicion.value = false;
  }
}

onMounted(() => {
  consultar();
  consultas = setInterval(consultar, props.intervaloSegundos * 1000);
  reloj = setInterval(tic, 250);
});
onUnmounted(detener);
</script>

<template>
  <section class="tarjeta partida" aria-label="Partida">
    <p v-if="!partida && !error" class="nota">Cargando la partida...</p>
    <p v-if="error" class="mensaje-error">{{ error }}</p>

    <!-- CUENTA REGRESIVA: 5 segundos antes del turno 1. -->
    <div v-if="fase === 'Starting'" class="cuenta-regresiva">
      <h2>¡Partida encontrada!</h2>
      <p class="numero" aria-hidden="true">{{ segundosRestantes || "¡Ya!" }}</p>
      <p aria-live="polite">
        {{
          segundosRestantes > 0
            ? `La partida comienza en ${segundosRestantes} ${segundosRestantes === 1 ? "segundo" : "segundos"}.`
            : "¡Comienza la partida!"
        }}
      </p>
      <p class="nota">Partida clasificatoria · apuesta de {{ partida.stake }} cubos.</p>
    </div>

    <!-- TABLERO -->
    <template v-else-if="enTablero">
      <header class="cabecera">
        <div>
          <h2 aria-live="polite">Turno {{ partida.turn }} de {{ partida.totalTurns }}</h2>
          <p class="nota">Partida clasificatoria · apuesta de {{ partida.stake }} cubos</p>
        </div>

        <div
          v-if="fase === 'Playing'"
          class="tiempo"
          :class="{ urgente: segundosRestantes <= 5 }"
        >
          <span>Tiempo del turno: <strong>{{ segundosRestantes }} s</strong></span>
          <div
            class="barra"
            role="progressbar"
            aria-label="Tiempo que le queda al turno"
            aria-valuemin="0"
            :aria-valuemax="partida.turnDurationSeconds"
            :aria-valuenow="segundosRestantes"
          >
            <div class="relleno" :style="{ width: `${porcentajeTurno}%` }"></div>
          </div>
        </div>
        <strong v-else class="tiempo">Terminaron los {{ partida.totalTurns }} turnos</strong>
      </header>

      <!-- RIVAL: de su mano y su deck solo se ve cuántas cartas tiene. -->
      <section class="jugador" aria-label="Tu rival">
        <h3>Rival</h3>
        <p class="datos">
          <span>Energía: <strong>{{ partida.rival.energy }}</strong></span>
          <span>Mano: <strong>{{ partida.rival.handCount }}</strong> cartas</span>
          <span>Deck: <strong>{{ partida.rival.deckCount }}</strong> cartas</span>
          <span>
            Cementerio:
            <strong>{{ partida.rival.graveyard.length || "vacío" }}</strong>
          </span>
        </p>
        <div class="reversos" aria-hidden="true">
          <span v-for="n in partida.rival.handCount" :key="n" class="reverso"></span>
        </div>
      </section>

      <!-- LAS 3 UBICACIONES: las mismas para los dos jugadores. -->
      <section class="ubicaciones" aria-label="Ubicaciones">
        <UbicacionTablero v-for="u in partida.locations" :key="u.position" :ubicacion="u" />
      </section>

      <!-- TU LADO -->
      <section class="jugador" aria-label="Tu lado">
        <h3>Tú</h3>
        <p class="datos">
          <span class="energia">
            Energía: <strong>{{ partida.me.energy }}</strong>
            <span class="nota">
              ({{ partida.me.baseEnergy }} del turno<template v-if="partida.me.locationEnergy">
                + {{ partida.me.locationEnergy }} de las ubicaciones</template>)
            </span>
          </span>
          <span>Deck: <strong>{{ partida.me.deckCount }}</strong> cartas</span>
          <span>
            Cementerio:
            <strong>{{ partida.me.graveyard.length || "vacío" }}</strong>
          </span>
        </p>

        <h4>Tu mano ({{ partida.me.hand.length }}/7)</h4>
        <ul class="mano">
          <li v-for="carta in partida.me.hand" :key="carta.cardId">
            <CartaVista
              :nombre="carta.name"
              :tipo="carta.type"
              :rareza="carta.rarity"
              :imagen="carta.thumbnailUrl"
              :costo="carta.cost"
              :poder="carta.power"
              :title="textoHabilidad(carta)"
            />
          </li>
        </ul>

        <template v-if="partida.me.graveyard.length">
          <h4>Tu cementerio</h4>
          <ul class="mano">
            <li v-for="carta in partida.me.graveyard" :key="carta.cardId">
              <CartaVista
                :nombre="carta.name"
                :tipo="carta.type"
                :rareza="carta.rarity"
                :imagen="carta.thumbnailUrl"
              />
            </li>
          </ul>
        </template>

        <p class="nota">
          El orden de tu deck es secreto, también para ti: solo se ve cuántas cartas quedan. La energía
          que no uses en un turno no pasa al siguiente.
        </p>
      </section>

      <p v-if="fase === 'TurnsOver'" class="nota">
        Terminaron los 6 turnos. Decidir quién gana estará disponible con la funcionalidad de
        resolver la partida; mientras tanto puedes rendirte.
      </p>

      <!-- RENDIRSE -->
      <div class="acciones">
        <button
          v-if="!confirmandoRendicion"
          type="button"
          class="rendirse"
          @click="confirmandoRendicion = true"
        >
          Rendirse
        </button>
        <div v-else class="confirmar">
          <p>
            ¿Seguro que quieres rendirte? Pierdes la partida y {{ partida.stake }} cubos; tu rival
            gana la apuesta, 3 puntos de Elo y una carta de recompensa.
          </p>
          <button type="button" class="rendirse" :disabled="rindiendo" @click="confirmarRendicion">
            {{ rindiendo ? "Rindiéndote..." : "Sí, rendirme" }}
          </button>
          <button
            type="button"
            class="cancelar"
            :disabled="rindiendo"
            @click="confirmandoRendicion = false"
          >
            Cancelar
          </button>
        </div>
      </div>
    </template>

    <!-- RESULTADO -->
    <div v-else-if="fase === 'Finished'" class="resultado" aria-live="polite">
      <template v-if="partida.outcome === 'Won'">
        <h2>¡Ganaste!</h2>
        <p v-if="partida.finishReason === 'Surrender'">Tu rival se rindió.</p>
      </template>
      <template v-else-if="partida.outcome === 'Lost'">
        <h2>Perdiste</h2>
        <p v-if="partida.finishReason === 'Surrender'">Te rendiste.</p>
      </template>
      <template v-else>
        <h2>Empate</h2>
      </template>

      <p>
        <strong>Elo:</strong> {{ conSigno(partida.eloChange) }} ·
        <strong>Cubos de la apuesta:</strong> {{ conSigno(partida.stakeCubes) }}
      </p>

      <div v-if="partida.rewardCard" class="recompensa">
        <img
          v-if="partida.rewardCard.thumbnailUrl"
          :src="partida.rewardCard.thumbnailUrl"
          :alt="partida.rewardCard.name"
        />
        <p>
          <strong>Carta de recompensa:</strong> {{ partida.rewardCard.name }}
          ({{ partida.rewardCard.rarity }})
        </p>
      </div>
      <p v-else-if="partida.rewardCubes > 0">
        <strong>Recompensa:</strong> {{ conSigno(partida.rewardCubes) }} cubos en lugar de la carta
        (no había cartas de la rareza sorteada o ya la tenías).
      </p>

      <p class="nota">
        La partida terminó en el turno {{ partida.turn || 1 }}. Ya puedes buscar otra partida.
      </p>
    </div>
  </section>
</template>

<style scoped>
.nota {
  color: var(--texto-suave);
  font-size: 0.9rem;
}

.cuenta-regresiva {
  text-align: center;
  padding: 1.5rem 0;
}

.cuenta-regresiva .numero {
  margin: 0.5rem 0;
  font-size: 4rem;
  font-weight: 700;
  line-height: 1;
  color: var(--acento);
}

.cabecera {
  display: flex;
  flex-wrap: wrap;
  justify-content: space-between;
  align-items: flex-start;
  gap: 0.75rem;
  margin-bottom: 0.75rem;
}

.cabecera h2 {
  margin: 0;
}

.cabecera .nota {
  margin: 0.15rem 0 0;
}

.tiempo {
  min-width: 220px;
}

.barra {
  height: 8px;
  margin-top: 0.3rem;
  border-radius: 999px;
  background: var(--borde);
  overflow: hidden;
}

.relleno {
  height: 100%;
  background: var(--acento);
  transition: width 0.25s linear;
}

.tiempo.urgente strong {
  color: var(--error);
}

.tiempo.urgente .relleno {
  background: var(--error);
}

.jugador {
  padding: 0.6rem 0.75rem;
  border: 1px solid var(--borde);
  border-radius: 8px;
  background: var(--fondo);
}

.jugador h3 {
  margin: 0 0 0.25rem;
}

.jugador h4 {
  margin: 0.5rem 0 0.4rem;
}

.datos {
  display: flex;
  flex-wrap: wrap;
  gap: 0.35rem 1.25rem;
  margin: 0;
}

.reversos {
  display: flex;
  flex-wrap: wrap;
  gap: 0.3rem;
  margin-top: 0.4rem;
}

.reverso {
  width: 26px;
  height: 36px;
  border-radius: 4px;
  border: 1px solid var(--borde);
  background: repeating-linear-gradient(45deg, var(--acento) 0 4px, var(--superficie) 4px 8px);
}

.ubicaciones {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 0.75rem;
  margin: 0.75rem 0;
}

@media (max-width: 640px) {
  .ubicaciones {
    grid-template-columns: 1fr;
  }
}

/* Mismo ancho mínimo por carta que la colección (Bienvenida.vue). */
.mano {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(130px, 1fr));
  gap: 0.6rem;
  list-style: none;
  padding: 0;
  margin: 0 0 0.5rem;
}

.acciones {
  margin-top: 0.75rem;
}

.rendirse {
  border-color: var(--error);
  color: var(--error);
}

.cancelar {
  margin-left: 0.75rem;
}

.confirmar {
  margin-top: 0.75rem;
  padding: 0.75rem;
  border: 1px solid var(--borde);
  border-radius: 6px;
}

.resultado h2 {
  margin: 0 0 0.25rem;
}

.recompensa {
  display: flex;
  align-items: center;
  gap: 0.75rem;
}

.recompensa img {
  width: 64px;
  height: auto;
  border-radius: 4px;
}
</style>
