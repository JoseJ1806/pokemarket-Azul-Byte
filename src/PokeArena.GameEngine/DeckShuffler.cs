namespace PokeArena.GameEngine;

// BARAJADOR DEL DECK (US #129): mezcla de Fisher-Yates completa.
//
// Se recorre el deck de adelante hacia atrás y cada posición recibe una carta al azar de las que
// todavía no tienen lugar. Así todos los órdenes posibles tienen la misma probabilidad. Como solo
// se intercambian cartas, el resultado tiene exactamente las mismas cartas que el deck.
public static class DeckShuffler
{
    public static IReadOnlyList<int> Shuffle(IReadOnlyCollection<int> cards, IGameRandom random)
    {
        // ToArray() hace una COPIA: el deck original no se toca.
        var deck = cards.ToArray();

        for (var i = 0; i < deck.Length - 1; i++)
        {
            var j = i + random.Next(deck.Length - i);
            (deck[i], deck[j]) = (deck[j], deck[i]);
        }

        return deck;
    }
}
