using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using PokeArena.GameEngine;

namespace PokeArena.Tests;

// PRUEBAS DE INTEGRACIÓN de Iniciar partida (US #129).
//
// Usan la misma API en memoria y la misma base que las pruebas del emparejamiento: dos jugadores
// inician sesión, arman su deck y se emparejan por HTTP, igual que la pantalla. Después consultan
// la partida como la consulta la vista de juego. El reloj de prueba se adelanta para pasar la
// cuenta regresiva y los turnos. El catálogo tiene 3 ubicaciones que permiten jugar cartas y 2 que
// no (MatchmakingApiFactory.SeedLocations).
[Collection("Matchmaking API")]
public class StartMatchIntegrationTests(MatchmakingApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    // ÉXITO: al encontrar rival, la partida queda preparada: 3 ubicaciones distintas, las mismas
    // para los dos y al menos 2 que permiten jugar; cada jugador con una mano inicial de 3 cartas de
    // su deck, 9 en el deck y el cementerio vacío; la apuesta de 4 cubos y la cuenta regresiva de 5
    // segundos antes del turno 1.
    [Fact]
    public async Task AMatchFound_IsPrepared_WithThreeLocationsAnInitialHandAndTheCountdown()
    {
        var (first, second, matchId) = await MatchTwoPlayersAsync();

        var seenByFirst = await GetMatchAsync(first, matchId);
        var seenBySecond = await GetMatchAsync(second, matchId);

        foreach (var (player, view) in new[] { (first, seenByFirst), (second, seenBySecond) })
        {
            Assert.Equal("Created", view.GetProperty("status").GetString());
            Assert.Equal("Starting", view.GetProperty("phase").GetString());
            Assert.Equal(0, view.GetProperty("turn").GetInt32());
            Assert.InRange(view.GetProperty("timeLeftMilliseconds").GetInt64(), 1, 5000);
            Assert.Equal(4, view.GetProperty("stake").GetInt32());

            var me = view.GetProperty("me");
            var hand = HandIds(view);
            Assert.Equal(3, hand.Count);
            Assert.All(hand, card => Assert.Contains(card, player.DeckCardIds));
            Assert.Equal(9, me.GetProperty("deckCount").GetInt32());
            Assert.Empty(me.GetProperty("graveyard").EnumerateArray());

            var rival = view.GetProperty("rival");
            Assert.Equal(3, rival.GetProperty("handCount").GetInt32());
            Assert.Equal(9, rival.GetProperty("deckCount").GetInt32());
            Assert.Empty(rival.GetProperty("graveyard").EnumerateArray());
        }

        var locations = seenByFirst.GetProperty("locations").EnumerateArray().ToList();
        Assert.Equal(3, locations.Select(location => location.GetProperty("locationId").GetInt32()).Distinct().Count());
        Assert.True(locations.Count(location => location.GetProperty("allowsPlayingCards").GetBoolean()) >= 2);
        Assert.Equal(LocationIds(seenByFirst), LocationIds(seenBySecond));
    }

    // ÉXITO: a los 5 segundos empieza el turno 1 para los dos: cada uno roba (4 en la mano), recibe
    // 2 de energía más la fija de las ubicaciones, y corre el tiempo del turno (30 segundos).
    [Fact]
    public async Task AfterTheCountdown_TurnOneStarts_WithADrawItsEnergyAndTheTimer()
    {
        var (first, _, matchId) = await MatchTwoPlayersAsync();
        factory.Clock.Advance(GameRules.StartDelay);

        var view = await GetMatchAsync(first, matchId);

        Assert.Equal("Playing", view.GetProperty("phase").GetString());
        Assert.Equal(1, view.GetProperty("turn").GetInt32());
        Assert.Equal(30, view.GetProperty("turnDurationSeconds").GetInt32());
        Assert.InRange(view.GetProperty("timeLeftMilliseconds").GetInt64(), 25_000, 30_000);

        var me = view.GetProperty("me");
        Assert.Equal(4, HandIds(view).Count);
        Assert.Equal(8, me.GetProperty("deckCount").GetInt32());
        Assert.Equal(2, me.GetProperty("baseEnergy").GetInt32());
        Assert.Equal(FixedEnergyOf(view), me.GetProperty("locationEnergy").GetInt32());
        Assert.Equal(2 + FixedEnergyOf(view), me.GetProperty("energy").GetInt32());

        var rival = view.GetProperty("rival");
        Assert.Equal(4, rival.GetProperty("handCount").GetInt32());
        Assert.Equal(me.GetProperty("energy").GetInt32(), rival.GetProperty("energy").GetInt32());
    }

    // ÉXITO y ALTERNO (repetición): cada turno dura 30 segundos y al empezar cada uno se roba la
    // siguiente carta (hasta 7) y la energía base sube 1 (2 a 7) sin acumular la anterior. Lo que ve
    // el jugador en cada turno es exactamente lo que el motor calcula con la preparación guardada:
    // las ubicaciones y el orden barajado quedan registrados y reproducen la partida.
    [Fact]
    public async Task EachTurn_FollowsTheRecordedPreparation_UntilTheSixTurnsAreOver()
    {
        var (first, second, matchId) = await MatchTwoPlayersAsync();
        var setup = (await factory.GetStoredMatchAsync(matchId)).ReadSetup();
        Assert.Equal(first.DeckCardIds.Order(), setup.ChallengerDeckOrder.Order());
        Assert.Equal(second.DeckCardIds.Order(), setup.OpponentDeckOrder.Order());
        Assert.Equal(setup.Locations.Select(location => location.LocationId), LocationIds(await GetMatchAsync(first, matchId)));

        factory.Clock.Advance(GameRules.StartDelay);
        for (var turn = 1; turn <= GameRules.TotalTurns; turn++)
        {
            if (turn > 1)
                factory.Clock.Advance(GameRules.TurnDuration);

            var view = await GetMatchAsync(first, matchId);
            var expected = TurnRules.StateAt(setup, turn).Challenger;
            var me = view.GetProperty("me");

            Assert.Equal(turn, view.GetProperty("turn").GetInt32());
            Assert.Equal(expected.Hand, HandIds(view));
            Assert.Equal(Math.Min(3 + turn, 7), HandIds(view).Count);
            Assert.Equal(expected.Deck.Count, me.GetProperty("deckCount").GetInt32());
            Assert.Equal(turn + 1, me.GetProperty("baseEnergy").GetInt32());
            Assert.Equal(expected.Energy, me.GetProperty("energy").GetInt32());
        }

        factory.Clock.Advance(GameRules.TurnDuration);
        var over = await GetMatchAsync(second, matchId);
        Assert.Equal("TurnsOver", over.GetProperty("phase").GetString());
        Assert.Equal(6, over.GetProperty("turn").GetInt32());
        Assert.Equal(0, over.GetProperty("timeLeftMilliseconds").GetInt64());
        Assert.Equal(TurnRules.StateAt(setup, 6).Opponent.Hand, HandIds(over));
    }

    // ERROR: si no hay 3 ubicaciones que cumplan las reglas (aquí solo 1 permite jugar cartas), la
    // partida no se crea y los dos vuelven a la búsqueda con un mensaje que explica la causa. Cuando
    // el catálogo se corrige, se emparejan normalmente.
    [Fact]
    public async Task WithoutLocationsThatMeetTheRules_TheMatchIsNotCreated_AndBothReturnToTheSearch()
    {
        await factory.SetAvailableLocationsAsync("Arena de pruebas", "Cueva sellada", "Templo vedado");
        var first = await NewPlayerAsync();
        var second = await NewPlayerAsync();

        await SearchAsync(first);
        var secondSearch = await ReadAsync(await SearchAsync(second));

        Assert.Equal("Waiting", secondSearch.GetProperty("status").GetString());
        Assert.Contains("permitan jugar cartas", secondSearch.GetProperty("message").GetString());
        var firstSearch = await GetSearchAsync(first);
        Assert.Equal("Waiting", firstSearch.GetProperty("status").GetString());
        Assert.Contains("permitan jugar cartas", firstSearch.GetProperty("message").GetString());
        Assert.Empty(await factory.GetMatchesAsync());

        await factory.SetLocationsAvailableAsync(true);
        Assert.Equal("MatchFound", (await GetSearchAsync(first)).GetProperty("status").GetString());
        Assert.Single(await factory.GetMatchesAsync());
    }

    // ERROR: ningún dato enviado por el cliente influye en las ubicaciones, el orden del deck ni la
    // mano inicial. El rival manda ubicaciones, un orden y una mano propios: se ignoran. Con el azar
    // del servidor en 0, salen las 3 primeras ubicaciones del catálogo que cumplen las reglas y la
    // mano son las 3 primeras cartas del deck guardado.
    [Fact]
    public async Task DataSentByTheClient_DoesNotInfluenceTheLocationsTheDeckOrderNorTheHand()
    {
        var ids = await factory.GetLocationIdsAsync();
        var first = await NewPlayerAsync();
        var second = await NewPlayerAsync();
        await SearchAsync(first);

        factory.Random.Enqueue(Enumerable.Repeat(0, 50).ToArray());
        var response = await second.Client.PostAsJsonAsync("/api/me/match-search", new
        {
            deckId = second.DeckId,
            locationIds = new[] { ids["Cueva sellada"], ids["Templo vedado"], ids["Volcán de pruebas"] },
            deckOrder = second.DeckCardIds.Reverse().ToArray(),
            hand = second.DeckCardIds.TakeLast(3).ToArray(),
            seed = 42,
        });
        factory.Random.Clear();
        var search = await ReadAsync(response);
        Assert.Equal("MatchFound", search.GetProperty("status").GetString());

        var view = await GetMatchAsync(second, search.GetProperty("matchId").GetGuid());

        Assert.Equal(
            [ids["Arena de pruebas"], ids["Bosque de pruebas"], ids["Volcán de pruebas"]],
            LocationIds(view));
        Assert.Equal(second.DeckCardIds.Order().Take(3), HandIds(view));
    }

    // ALTERNO: ningún jugador ve el orden de su deck ni el del rival. Del deck propio solo llega la
    // cantidad y del rival ni siquiera la mano: en toda la respuesta, las únicas cartas que aparecen
    // son las de la mano de quien consulta.
    [Fact]
    public async Task NoPlayerCanSeeTheOrderOfAnyDeck_NorTheRivalsHand()
    {
        var (first, second, matchId) = await MatchTwoPlayersAsync();
        factory.Clock.Advance(GameRules.StartDelay);

        var view = await GetMatchAsync(first, matchId);

        Assert.Equal(
            ["baseEnergy", "deckCount", "energy", "graveyard", "hand", "locationEnergy", "playerId"],
            PropertyNames(view.GetProperty("me")));
        Assert.Equal(
            ["baseEnergy", "deckCount", "energy", "graveyard", "handCount", "locationEnergy", "playerId"],
            PropertyNames(view.GetProperty("rival")));

        // Exactamente las 4 cartas de su mano, ni una más: ni las 8 que le quedan en el deck (en
        // ningún orden) ni las del rival.
        var cardIdsInTheResponse = CardIdsIn(view);
        Assert.Equal(4, cardIdsInTheResponse.Count);
        Assert.Equal(HandIds(view).Order(), cardIdsInTheResponse.Order());

        var setup = (await factory.GetStoredMatchAsync(matchId)).ReadSetup();
        Assert.Empty(cardIdsInTheResponse.Intersect(setup.ChallengerDeckOrder.Skip(4)));
        Assert.Equal(4, (await GetMatchAsync(second, matchId)).GetProperty("rival").GetProperty("handCount").GetInt32());
    }

    // ÉXITO: el botón Rendirse está en la vista de juego. Rendirse en pleno turno termina la partida
    // y el tablero queda como estaba en ese turno.
    [Fact]
    public async Task SurrenderingDuringATurn_EndsTheMatch_AndTheBoardStaysInThatTurn()
    {
        var (first, second, matchId) = await MatchTwoPlayersAsync();
        factory.Clock.Advance(GameRules.StartDelay + GameRules.TurnDuration);
        factory.Random.Enqueue(99); // Legendaria: no hay, el ganador recibe 20 cubos.

        var surrender = await first.Client.PostAsync($"/api/me/matches/{matchId}/surrender", null);
        Assert.Equal(HttpStatusCode.OK, surrender.StatusCode);
        factory.Clock.Advance(TimeSpan.FromMinutes(2));

        var view = await GetMatchAsync(second, matchId);
        Assert.Equal("Finished", view.GetProperty("status").GetString());
        Assert.Equal("Finished", view.GetProperty("phase").GetString());
        Assert.Equal("Won", view.GetProperty("outcome").GetString());
        Assert.Equal(2, view.GetProperty("turn").GetInt32());
        Assert.Equal(0, view.GetProperty("timeLeftMilliseconds").GetInt64());
        Assert.Equal(5, HandIds(view).Count);
    }

    // -------------------------------------------------------------------- AYUDAS ----

    public sealed record Player(Guid Id, HttpClient Client, Guid DeckId, IReadOnlyList<int> DeckCardIds);

    private async Task<(Player First, Player Second, Guid MatchId)> MatchTwoPlayersAsync()
    {
        var first = await NewPlayerAsync();
        var second = await NewPlayerAsync();
        await SearchAsync(first);
        var search = await ReadAsync(await SearchAsync(second));
        Assert.Equal("MatchFound", search.GetProperty("status").GetString());
        return (first, second, search.GetProperty("matchId").GetGuid());
    }

    // Un jugador nuevo: inicia sesión (15 cartas y 1.000 cubos) y arma un deck con 12.
    private async Task<Player> NewPlayerAsync()
    {
        var client = factory.CreateClient();
        var signIn = await client.PostAsJsonAsync(
            "/api/auth/google",
            new { idToken = FakeGoogleProvider.ValidToken($"iniciar-{Guid.NewGuid():N}") });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        var body = await signIn.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());

        var collection = await client.GetFromJsonAsync<JsonElement>("/api/me/collection");
        var cardIds = collection.GetProperty("cards").EnumerateArray()
            .Select(card => card.GetProperty("cardId").GetInt32())
            .Take(12)
            .ToList();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/me/decks")
        {
            Content = JsonContent.Create(new { name = "Principal", cardIds })
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var deck = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, deck.StatusCode);
        var deckBody = await deck.Content.ReadFromJsonAsync<JsonElement>();

        return new Player(
            body.GetProperty("player").GetProperty("id").GetGuid(),
            client,
            deckBody.GetProperty("id").GetGuid(),
            deckBody.GetProperty("cardIds").EnumerateArray().Select(card => card.GetInt32()).ToList());
    }

    private static Task<HttpResponseMessage> SearchAsync(Player player) =>
        player.Client.PostAsJsonAsync("/api/me/match-search", new { deckId = player.DeckId });

    private static async Task<JsonElement> GetSearchAsync(Player player)
    {
        var response = await player.Client.GetAsync("/api/me/match-search");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync(response);
    }

    private static async Task<JsonElement> GetMatchAsync(Player player, Guid matchId)
    {
        var response = await player.Client.GetAsync($"/api/me/matches/{matchId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync(response);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static List<int> HandIds(JsonElement view) =>
        view.GetProperty("me").GetProperty("hand").EnumerateArray()
            .Select(card => card.GetProperty("cardId").GetInt32())
            .ToList();

    private static List<int> LocationIds(JsonElement view) =>
        view.GetProperty("locations").EnumerateArray()
            .Select(location => location.GetProperty("locationId").GetInt32())
            .ToList();

    // Energía fija de las ubicaciones de la partida. Sin cartas jugadas, la energía por cartas es 0.
    private static int FixedEnergyOf(JsonElement view) =>
        view.GetProperty("locations").EnumerateArray()
            .Where(location => location.GetProperty("energyMode").GetString() == "Fija")
            .Sum(location => location.GetProperty("energyAmount").GetInt32());

    private static List<string> PropertyNames(JsonElement element) =>
        element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToList();

    // Todos los valores "cardId" de la respuesta, en cualquier nivel.
    private static List<int> CardIdsIn(JsonElement element)
    {
        var found = new List<int>();
        Collect(element);
        return found;

        void Collect(JsonElement node)
        {
            switch (node.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in node.EnumerateObject())
                    {
                        if (property.Name == "cardId" && property.Value.ValueKind == JsonValueKind.Number)
                            found.Add(property.Value.GetInt32());
                        else
                            Collect(property.Value);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in node.EnumerateArray())
                        Collect(item);
                    break;
            }
        }
    }
}
