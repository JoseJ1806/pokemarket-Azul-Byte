namespace PokeArena.GameEngine;

// Resultado de elegir las ubicaciones: las 3 elegidas, o por qué no se pudo.
public sealed record LocationSelection(IReadOnlyList<MatchLocation> Locations, MatchProblem? Problem)
{
    public static LocationSelection Chosen(IReadOnlyList<MatchLocation> locations) => new(locations, null);

    public static LocationSelection Failed(MatchProblem problem) => new([], problem);
}

// SELECTOR DE UBICACIONES (US #129): elige al azar 3 ubicaciones DISTINTAS del catálogo y
// garantiza que al menos 2 permitan jugar cartas.
//
// Algoritmo: mezcla de Fisher-Yates sobre la marcha, igual que InitialCardSelector (Colección).
// Se saca al azar una de las ubicaciones que quedan y se decide si entra:
// - si permite jugar cartas, entra;
// - si no, entra solo si todavía no se eligió otra que no permite jugar.
// Con 3 ubicaciones y como máximo 1 que no permite jugar, al menos 2 permiten jugar. Como una
// ubicación ya sacada nunca se vuelve a sacar, no se repite ninguna. Y si el catálogo tiene al
// menos 2 que permiten jugar, siempre se completan las 3.
//
// Si el catálogo no alcanza (menos de 3 ubicaciones, o menos de 2 que permitan jugar), no se
// elige nada y se explica la causa: la partida no se crea.
public static class LocationSelector
{
    public static LocationSelection Select(IReadOnlyCollection<MatchLocation> catalog, IGameRandom random)
    {
        var pool = catalog.DistinctBy(location => location.LocationId).ToArray();
        var playable = pool.Count(location => location.AllowsPlayingCards);

        if (pool.Length < GameRules.LocationsPerMatch)
            return LocationSelection.Failed(new MatchProblem(
                "not-enough-locations",
                $"Se necesitan {GameRules.LocationsPerMatch} ubicaciones distintas disponibles y el catálogo " +
                $"tiene {pool.Length}."));

        if (playable < GameRules.MinPlayableLocations)
            return LocationSelection.Failed(new MatchProblem(
                "not-enough-playable-locations",
                $"Se necesitan al menos {GameRules.MinPlayableLocations} ubicaciones que permitan jugar cartas " +
                $"(límite mayor que 0 y sin restricción en todos los turnos) y el catálogo tiene {playable}."));

        const int maxNotPlayable = GameRules.LocationsPerMatch - GameRules.MinPlayableLocations;
        var chosen = new List<MatchLocation>(GameRules.LocationsPerMatch);
        var notPlayableChosen = 0;

        for (var i = 0; i < pool.Length && chosen.Count < GameRules.LocationsPerMatch; i++)
        {
            // Se elige una posición al azar entre i y el final (las que todavía no se sacaron).
            var j = i + random.Next(pool.Length - i);
            (pool[i], pool[j]) = (pool[j], pool[i]);

            var candidate = pool[i];
            if (!candidate.AllowsPlayingCards)
            {
                if (notPlayableChosen == maxNotPlayable)
                    continue;
                notPlayableChosen++;
            }

            chosen.Add(candidate);
        }

        return LocationSelection.Chosen(chosen);
    }
}
