<script setup>
// PANTALLA DE LA FILA DE BÚSQUEDA (Sprint 3, US Buscar partida y Consultar y salir de la
// búsqueda).
//
// Qué hace: el jugador elige uno de sus decks y busca partida. Mientras espera, la pantalla
// consulta el estado cada pocos segundos y muestra el tiempo de espera y el rango de Elo que
// se acepta en ese momento. Puede salir de la búsqueda. Cuando se encuentra rival, muestra la
// partida asignada.
//
// Dónde están las reglas: todas en la API (deck válido, 8 cubos, una sola búsqueda abierta,
// partida activa). Aquí solo se muestra el resultado y, si la API rechaza algo, su mensaje.
//
// Por qué se consulta cada pocos segundos: la API saca de la búsqueda a quien deja de
// consultarla (#128). Esta pantalla se esconde con v-show al cambiar de pestaña, así que sigue
// consultando aunque el jugador mire otra pestaña.
//
// Partida encontrada (US #135 y #136): se muestra la partida y el botón "Rendirse". El primero
// que se rinde pierde la apuesta y el rival gana. Mientras la partida sigue en curso, la
// pantalla la consulta cada pocos segundos para que el rival vea el resultado en cuanto alguien
// se rinde. Al terminar, avisa a App.vue para que se actualicen los cubos, el Elo y la colección.

import { computed, onMounted, onUnmounted, ref, watch } from "vue";
import { listarMisDecks } from "../api/decks.js";
import {
  buscarPartida,
  consultarBusqueda,
  salirDeBusqueda,
} from "../api/emparejamiento.js";
import { obtenerPartida, rendirse } from "../api/partidas.js";

const props = defineProps({
  // App.vue sube este número cada vez que cambia el token guardado (inicio o cierre de
  // sesión). Al cambiar, se vuelve a pedir todo.
  versionToken: { type: Number, default: 0 },
});

// Avisa que una partida terminó (para refrescar cubos, Elo y colección en las otras pantallas).
const emit = defineEmits(["partida-terminada"]);

const decks = ref([]);
const deckId = ref("");
const busqueda = ref(null); // la búsqueda más reciente tal como la devuelve la API
const haySesion = ref(true);
const enviando = ref(false);
const error = ref(""); // por qué la API rechazó cargar, buscar o salir
// Fallo de la consulta periódica (por ejemplo, sin conexión). Va aparte de 'error' porque se
// borra solo en cuanto la API vuelve a responder (ver mostrar).
const errorConsulta = ref("");
let temporizador = null;

// La partida encontrada, vista por este jugador, tal como la devuelve la API.
const partida = ref(null);
const errorPartida = ref("");
const confirmandoRendicion = ref(false);
const rindiendo = ref(false);
let temporizadorPartida = null;
// Partidas cuyo final ya se avisó a App.vue (para avisar una sola vez).
const terminadasAvisadas = new Set();

const enEspera = computed(() => busqueda.value?.status === "Waiting");
const partidaEnCurso = computed(() => partida.value?.status === "Created");
const partidaTerminada = computed(() => partida.value?.status === "Finished");
const nombreDeckBuscado = computed(
  () => decks.value.find((d) => d.id === busqueda.value?.deckId)?.name ?? "",
);
const puedeBuscar = computed(
  () => deckId.value !== "" && !enEspera.value && !enviando.value && !partidaEnCurso.value,
);

// Texto con signo para los cambios de Elo y cubos: "+3", "-4", "+0".
function conSigno(numero) {
  return numero < 0 ? `${numero}` : `+${numero}`;
}

// Texto de cada estado del modelo de la V3.
const ESTADOS = {
  Waiting: "En espera",
  MatchFound: "Partida encontrada",
  Cancelled: "Cancelada",
  Expired: "Expirada",
};

const textoEstado = computed(() => {
  const b = busqueda.value;
  if (!b) return "";
  if (b.status === "Waiting" && b.creatingMatch) return "Rival encontrado: creando la partida...";
  return ESTADOS[b.status] ?? b.status;
});

// Consulta periódica mientras la búsqueda está en espera.
function detenerConsultas() {
  if (temporizador) clearInterval(temporizador);
  temporizador = null;
}

function iniciarConsultas() {
  detenerConsultas();
  const segundos = busqueda.value?.pollIntervalSeconds ?? 2;
  temporizador = setInterval(consultar, segundos * 1000);
}

// Muestra lo que respondió la API. Solo se llama con una respuesta, así que la API volvió a
// responder y el aviso de una consulta fallida ya no aplica.
function mostrar(nueva) {
  busqueda.value = nueva;
  errorConsulta.value = "";
  if (nueva?.status === "Waiting") {
    // La lista muestra el deck con el que se está buscando.
    deckId.value = nueva.deckId;
    if (!temporizador) iniciarConsultas();
  } else {
    detenerConsultas();
  }
}

async function consultar() {
  try {
    mostrar(await consultarBusqueda());
  } catch (e) {
    // Un fallo de red no cancela la búsqueda: se vuelve a intentar en la próxima consulta.
    errorConsulta.value = `${e.message} Se vuelve a intentar en unos segundos.`;
  }
}

async function cargar() {
  detenerConsultas();
  error.value = "";
  errorConsulta.value = "";
  try {
    decks.value = await listarMisDecks();
    haySesion.value = true;
    // Si el deck elegido no está en la lista (por ejemplo, se inició sesión con otra cuenta),
    // se elige el primero.
    if (!decks.value.some((d) => d.id === deckId.value)) deckId.value = decks.value[0]?.id ?? "";
    // Si el jugador ya tenía una búsqueda (por ejemplo, recargó la página), se retoma.
    mostrar(await consultarBusqueda());
  } catch (e) {
    decks.value = [];
    busqueda.value = null;
    // 401 (sin sesión) y 404 (token que no es de un jugador) son situaciones normales.
    haySesion.value = e.estado !== 401 && e.estado !== 404;
    if (haySesion.value) error.value = e.message;
  }
}

async function buscar() {
  enviando.value = true;
  error.value = "";
  try {
    mostrar(await buscarPartida(deckId.value));
  } catch (e) {
    error.value = e.message;
  } finally {
    enviando.value = false;
  }
}

async function salir() {
  enviando.value = true;
  error.value = "";
  try {
    mostrar(await salirDeBusqueda());
  } catch (e) {
    // Por ejemplo, ya se encontró partida: la API dice cuál. Se refresca el estado.
    error.value = e.message;
    await consultar();
  } finally {
    enviando.value = false;
  }
}

// ---- Partida encontrada: consultar y rendirse ----

function detenerConsultasPartida() {
  if (temporizadorPartida) clearInterval(temporizadorPartida);
  temporizadorPartida = null;
}

function mostrarPartida(nueva) {
  partida.value = nueva;
  errorPartida.value = "";
  if (nueva?.status === "Created") {
    if (!temporizadorPartida) {
      const segundos = busqueda.value?.pollIntervalSeconds ?? 2;
      temporizadorPartida = setInterval(consultarPartida, segundos * 1000);
    }
    return;
  }

  detenerConsultasPartida();
  confirmandoRendicion.value = false;
  if (nueva?.status === "Finished" && !terminadasAvisadas.has(nueva.matchId)) {
    terminadasAvisadas.add(nueva.matchId);
    emit("partida-terminada");
  }
}

async function consultarPartida() {
  const matchId = busqueda.value?.matchId;
  if (!matchId) return;
  try {
    mostrarPartida(await obtenerPartida(matchId));
  } catch (e) {
    errorPartida.value = `${e.message} Se vuelve a intentar en unos segundos.`;
  }
}

async function confirmarRendicion() {
  const matchId = busqueda.value?.matchId;
  if (!matchId) return;
  rindiendo.value = true;
  errorPartida.value = "";
  try {
    mostrarPartida(await rendirse(matchId));
  } catch (e) {
    // Por ejemplo, el rival se rindió primero (409): se muestra el resultado actualizado.
    errorPartida.value = e.message;
    await consultarPartida();
  } finally {
    rindiendo.value = false;
    confirmandoRendicion.value = false;
  }
}

// Cada vez que la búsqueda pasa a "Partida encontrada" (o cambia de partida), se carga la
// partida. Si la búsqueda ya no tiene partida, se deja de consultar.
watch(
  () => (busqueda.value?.status === "MatchFound" ? busqueda.value.matchId : null),
  (matchId) => {
    detenerConsultasPartida();
    partida.value = null;
    errorPartida.value = "";
    confirmandoRendicion.value = false;
    if (matchId) consultarPartida();
  },
);

onMounted(cargar);
onUnmounted(() => {
  detenerConsultas();
  detenerConsultasPartida();
});
watch(() => props.versionToken, cargar);
</script>

<template>
  <section v-if="!haySesion" class="tarjeta">
    <h2>Buscar partida</h2>
    <p class="nota">Inicia sesión con Google como jugador para buscar partida.</p>
  </section>

  <section v-else class="tarjeta">
    <h2>Buscar partida</h2>

    <p v-if="decks.length === 0" class="nota">
      Necesitas un deck de 12 cartas para buscar partida. Ármalo en la pestaña "Armar deck".
    </p>

    <form v-else @submit.prevent="buscar">
      <label>
        Deck
        <!-- El deck no se puede cambiar mientras la búsqueda está abierta (#127). -->
        <select v-model="deckId" :disabled="enEspera">
          <option v-for="deck in decks" :key="deck.id" :value="deck.id">
            {{ deck.name }} ({{ deck.cardCount }} cartas)
          </option>
        </select>
      </label>

      <p>
        <button type="submit" class="primario" :disabled="!puedeBuscar">
          {{ enviando && !enEspera ? "Buscando..." : "Buscar partida" }}
        </button>
        <button
          v-if="enEspera"
          type="button"
          class="salir"
          :disabled="enviando || busqueda.creatingMatch"
          @click="salir"
        >
          Salir de la búsqueda
        </button>
      </p>
    </form>

    <p v-if="error" class="mensaje-error">{{ error }}</p>
    <p v-if="errorConsulta" class="mensaje-error">{{ errorConsulta }}</p>

    <div v-if="busqueda" class="estado" aria-live="polite">
      <p>
        <strong>Estado:</strong> {{ textoEstado }}
        <span v-if="nombreDeckBuscado" class="nota"> · deck "{{ nombreDeckBuscado }}"</span>
      </p>

      <template v-if="enEspera">
        <p>
          <strong>Tiempo de espera:</strong> {{ busqueda.waitedSeconds }} s ·
          <strong>Rango de Elo aceptado:</strong> ±{{ busqueda.eloRange }}
        </p>
        <p class="nota">
          El rango se amplía mientras esperas. Mantén esta página abierta: si dejas de consultar
          durante {{ busqueda.inactivityTimeoutSeconds }} segundos, sales de la búsqueda.
        </p>
      </template>

      <p v-if="busqueda.message" class="nota">{{ busqueda.message }}</p>

      <!-- RN-17: a los 60 segundos sin rival se ofrece el bot. El bot (#140) todavía no
           existe, así que la oferta se muestra pero no se puede aceptar. -->
      <div v-if="busqueda.botOfferAvailable" class="oferta-bot">
        <p>Llevas más de 60 segundos sin rival. Puedes seguir esperando o jugar contra el bot.</p>
        <button type="button" disabled>Jugar contra el bot</button>
        <p class="nota">Jugar contra el bot estará disponible con la funcionalidad del bot.</p>
      </div>

      <div v-if="busqueda.status === 'MatchFound'" class="tarjeta">
        <h3>¡Partida encontrada!</h3>
        <p><strong>Partida:</strong> {{ busqueda.matchId }}</p>

        <template v-if="partidaEnCurso">
          <p>
            <strong>Estado:</strong> en curso ·
            <strong>Apuesta:</strong> {{ partida.stake }} cubos
          </p>
          <p class="nota">
            Si te rindes, pierdes la partida y la apuesta; tu rival gana la apuesta, 3 puntos de
            Elo y una carta de recompensa.
          </p>

          <p v-if="!confirmandoRendicion">
            <button type="button" class="rendirse" @click="confirmandoRendicion = true">
              Rendirse
            </button>
          </p>
          <div v-else class="confirmar">
            <p>¿Seguro que quieres rendirte? Pierdes {{ partida.stake }} cubos.</p>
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
        </template>

        <div v-if="partidaTerminada" class="resultado" aria-live="polite">
          <template v-if="partida.outcome === 'Won'">
            <h4>¡Ganaste!</h4>
            <p v-if="partida.finishReason === 'Surrender'">Tu rival se rindió.</p>
          </template>
          <template v-else-if="partida.outcome === 'Lost'">
            <h4>Perdiste</h4>
            <p v-if="partida.finishReason === 'Surrender'">Te rendiste.</p>
          </template>
          <template v-else>
            <h4>Empate</h4>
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
            <strong>Recompensa:</strong> {{ conSigno(partida.rewardCubes) }} cubos en lugar de la
            carta (no había cartas de la rareza sorteada o ya la tenías).
          </p>

          <p class="nota">Ya puedes buscar otra partida.</p>
        </div>

        <p v-if="errorPartida" class="mensaje-error">{{ errorPartida }}</p>
      </div>

      <p v-if="busqueda.status === 'Cancelled'" class="nota">
        Saliste de la búsqueda. Puedes buscar de nuevo cuando quieras.
      </p>
      <p v-if="busqueda.status === 'Expired'" class="nota">
        La búsqueda expiró porque dejaste de consultarla. Puedes buscar de nuevo.
      </p>
    </div>
  </section>
</template>

<style scoped>
.estado {
  margin-top: 1rem;
  padding-top: 0.5rem;
  border-top: 1px solid var(--borde);
}

.salir {
  margin-left: 0.75rem;
}

.oferta-bot {
  margin: 0.75rem 0;
  padding: 0.75rem;
  border: 1px dashed var(--borde);
  border-radius: 6px;
}

.rendirse {
  border-color: var(--error);
  color: var(--error);
}

.cancelar {
  margin-left: 0.75rem;
}

.confirmar,
.resultado {
  margin-top: 0.75rem;
  padding: 0.75rem;
  border: 1px solid var(--borde);
  border-radius: 6px;
}

.resultado h4 {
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
