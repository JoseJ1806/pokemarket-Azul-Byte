using PokeArena.Api.Modules.Collection.Application;
using PokeArena.GameEngine;

namespace PokeArena.Api.Modules.Matches.Infrastructure;

// ADAPTADOR: el azar del motor de juego es el mismo puerto de azar de la API (IRandomSource). En
// producción es el generador criptográfico del servidor (SystemRandomSource), así que nadie puede
// predecir ni influir en las ubicaciones ni en el orden de los decks (US #129, RNF-SEG-06). En las
// pruebas es un doble controlado.
public sealed class ServerGameRandom(IRandomSource random) : IGameRandom
{
    public int Next(int maxExclusive) => random.Next(maxExclusive);
}
