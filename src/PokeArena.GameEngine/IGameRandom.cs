namespace PokeArena.GameEngine;

// PUERTO DE AZAR DEL MOTOR.
//
// El motor decide al azar las ubicaciones y el orden de cada deck, pero no sabe de dónde salen los
// números. En la API es el generador criptográfico del servidor (el mismo de la colección inicial
// y de las recompensas) y en las pruebas, una lista fija. Así ningún dato del cliente puede
// influir en el azar (US #129) y las pruebas pueden predecir el resultado.
public interface IGameRandom
{
    // Un entero n tal que 0 <= n < maxExclusive.
    int Next(int maxExclusive);
}
