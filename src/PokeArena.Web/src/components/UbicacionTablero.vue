<script setup>
// UNA UBICACIÓN DEL TABLERO (Sprint 3, US #129 Iniciar partida).
//
// Dibuja una de las 3 ubicaciones de la partida, tal como la manda la API: la imagen, el nombre,
// sus reglas (límite de cartas, energía extra y efecto) y las cartas de cada jugador en ella. Las
// 3 ubicaciones son las mismas para los dos jugadores; arriba va el lado del rival y abajo el tuyo.
//
// Mientras no exista jugar cartas, los dos lados están vacíos, pero ya muestran el límite: así se
// ve cuántas cartas caben y qué ubicación no permite jugar.
//
// Los textos de las reglas se arman aquí a partir de la configuración (los nombres de los efectos
// y sus parámetros son los mismos que usa Crear ubicación). No se calcula nada del juego: la
// energía de cada jugador ya viene calculada en la partida.

import { computed } from "vue";

const props = defineProps({
  // Una ubicación de partida.locations: { position, name, description, thumbnailUrl, cardLimit,
  // energyMode, energyAmount, effectType, effectParameters, restrictedTurns, allowsPlayingCards,
  // restrictedThisTurn, myCards, rivalCards }.
  ubicacion: { type: Object, required: true },
});

const TOTAL_TURNOS = 6;

function conSigno(numero) {
  return numero < 0 ? `${numero}` : `+${numero}`;
}

// [1] -> "el turno 1"; [1, 2] -> "los turnos 1 y 2"; [1, 2, 3] -> "los turnos 1, 2 y 3".
function listaTurnos(turnos) {
  if (turnos.length === 1) return `el turno ${turnos[0]}`;
  return `los turnos ${turnos.slice(0, -1).join(", ")} y ${turnos[turnos.length - 1]}`;
}

const textoLimite = computed(() => {
  const limite = props.ubicacion.cardLimit;
  if (limite === 0) return "No se pueden jugar cartas aquí (límite 0).";
  return `Hasta ${limite} ${limite === 1 ? "carta" : "cartas"} por jugador.`;
});

const textoEnergia = computed(() => {
  const { energyMode, energyAmount } = props.ubicacion;
  if (energyAmount === 0) return "Sin energía extra.";
  return energyMode === "PorCartas"
    ? `+${energyAmount} de energía por cada carta tuya aquí, al inicio del turno.`
    : `+${energyAmount} de energía al inicio de cada turno.`;
});

const textoEfecto = computed(() => {
  const { effectType, restrictedTurns } = props.ubicacion;
  const parametros = props.ubicacion.effectParameters ?? {};

  if (effectType === "BonificacionPorTipo")
    return `Cartas de tipo ${parametros.tipo}: ${conSigno(parametros.cantidad)} de poder aquí.`;

  if (effectType === "ModificadorDeCosto") {
    const cartas = parametros.tipoAfectado ? `Las cartas de tipo ${parametros.tipoAfectado}` : "Las cartas";
    const cantidad = parametros.cantidad ?? 0;
    if (cantidad === 0) return `${cartas} cuestan lo mismo aquí.`;
    return `${cartas} cuestan ${Math.abs(cantidad)} ${cantidad < 0 ? "menos" : "más"} aquí.`;
  }

  if (effectType === "RestriccionPorTurno") {
    const turnos = restrictedTurns ?? [];
    if (turnos.length >= TOTAL_TURNOS) return "No se pueden jugar cartas en ningún turno.";
    return `No se pueden jugar cartas en ${listaTurnos(turnos)}.`;
  }

  return "Sin efecto.";
});
</script>

<template>
  <article
    class="ubicacion"
    :class="{ 'sin-juego': !ubicacion.allowsPlayingCards, bloqueada: ubicacion.restrictedThisTurn }"
  >
    <!-- Lado del rival: sus cartas en esta ubicación. -->
    <div class="lado" aria-label="Cartas del rival en esta ubicación">
      <span class="conteo">Rival: {{ ubicacion.rivalCards.length }}/{{ ubicacion.cardLimit }}</span>
      <ul v-if="ubicacion.rivalCards.length" class="cartas-lado">
        <li v-for="carta in ubicacion.rivalCards" :key="carta.cardId">
          {{ carta.name }} ({{ carta.power }})
        </li>
      </ul>
    </div>

    <div class="centro">
      <img v-if="ubicacion.thumbnailUrl" :src="ubicacion.thumbnailUrl" :alt="ubicacion.name" />
      <div v-else class="sin-imagen">Sin imagen</div>

      <h4>{{ ubicacion.name }}</h4>
      <p class="descripcion">{{ ubicacion.description }}</p>

      <ul class="reglas">
        <li>{{ textoLimite }}</li>
        <li>{{ textoEnergia }}</li>
        <li>{{ textoEfecto }}</li>
      </ul>

      <p v-if="!ubicacion.allowsPlayingCards" class="insignia">No permite jugar cartas</p>
      <p v-else-if="ubicacion.restrictedThisTurn" class="insignia">Bloqueada en este turno</p>
    </div>

    <!-- Tu lado: tus cartas en esta ubicación. -->
    <div class="lado" aria-label="Tus cartas en esta ubicación">
      <span class="conteo">Tú: {{ ubicacion.myCards.length }}/{{ ubicacion.cardLimit }}</span>
      <ul v-if="ubicacion.myCards.length" class="cartas-lado">
        <li v-for="carta in ubicacion.myCards" :key="carta.cardId">
          {{ carta.name }} ({{ carta.power }})
        </li>
      </ul>
    </div>
  </article>
</template>

<style scoped>
.ubicacion {
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
  padding: 0.6rem;
  border: 1px solid var(--borde);
  border-radius: 8px;
  background: var(--fondo);
  min-width: 0;
}

.ubicacion.bloqueada {
  outline: 2px dashed var(--error);
  outline-offset: -2px;
}

.ubicacion.sin-juego .centro img {
  filter: grayscale(0.8);
}

.lado {
  min-height: 2.5rem;
  padding: 0.35rem 0.5rem;
  border: 1px dashed var(--borde);
  border-radius: 6px;
  font-size: 0.85rem;
}

/* Tu lado queda siempre abajo, alineado en las 3 ubicaciones aunque sus textos midan distinto. */
.lado:last-child {
  margin-top: auto;
}

.conteo {
  color: var(--texto-suave);
}

.cartas-lado {
  margin: 0.25rem 0 0;
  padding-left: 1rem;
}

.centro {
  text-align: center;
}

.centro img {
  width: 100%;
  aspect-ratio: 4 / 3;
  object-fit: cover;
  border-radius: 6px;
}

.sin-imagen {
  padding: 1.5rem 0;
  color: var(--texto-suave);
  border: 1px solid var(--borde);
  border-radius: 6px;
}

.centro h4 {
  margin: 0.35rem 0 0.15rem;
}

.descripcion {
  margin: 0 0 0.35rem;
  color: var(--texto-suave);
  font-size: 0.85rem;
  overflow-wrap: anywhere;
}

.reglas {
  margin: 0;
  padding: 0;
  list-style: none;
  font-size: 0.85rem;
  text-align: left;
}

.reglas li + li {
  margin-top: 0.2rem;
}

.insignia {
  display: inline-block;
  margin: 0.4rem 0 0;
  padding: 0.1rem 0.5rem;
  border: 1px solid var(--error);
  border-radius: 999px;
  color: var(--error);
  font-size: 0.8rem;
  font-weight: 600;
}
</style>
