using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using PokeArena.Api.Modules.Matches.Infrastructure;

namespace PokeArena.Tests;

// PRUEBAS DE INTEGRACIÓN de RENDIRSE (Run de #134, que termina la partida según #135 y asigna
// recompensas y castigos según #136).
//
// Usan la misma API en memoria y la misma base que las pruebas del emparejamiento: dos
// jugadores inician sesión, arman su deck y se emparejan por HTTP. Después uno se rinde.
//
// El sorteo de la carta de recompensa usa ScriptedRandomSource: la prueba encola la rareza
// (0 = Común, 99 = Legendaria) y la posición de la carta dentro de esa rareza. La factoría solo
// tiene cartas Comunes, así que una Legendaria nunca existe.
[Collection("Matchmaking API")]
public class SurrenderMatchIntegrationTests(MatchmakingApiFactory factory) : IAsyncLifetime
{
    private const int InitialCubes = 1000;
    private const int Stake = 4;

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    // ÉXITO: el que se rinde pierde la apuesta; el rival gana la apuesta, 3 de Elo y una carta.
    [Fact]
    public async Task Surrendering_EndsTheMatch_AndTheRivalWinsTheStakeEloAndARewardCard()
    {
        var (loser, winner, matchId) = await MatchTwoPlayersAsync();
        var commons = await factory.GetAvailableCardIdsAsync("Común");
        var rewardCard = commons.First(card => !winner.CollectionCardIds.Contains(card));
        factory.Random.Enqueue(0, commons.IndexOf(rewardCard));

        var response = await SurrenderAsync(loser, matchId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lost = await ReadAsync(response);
        Assert.Equal("Finished", lost.GetProperty("status").GetString());
        Assert.Equal("Surrender", lost.GetProperty("finishReason").GetString());
        Assert.Equal("Lost", lost.GetProperty("outcome").GetString());
        Assert.Equal(0, lost.GetProperty("eloChange").GetInt32());
        Assert.Equal(-Stake, lost.GetProperty("stakeCubes").GetInt32());

        var won = await GetMatchAsync(winner, matchId);
        Assert.Equal("Won", won.GetProperty("outcome").GetString());
        Assert.Equal(3, won.GetProperty("eloChange").GetInt32());
        Assert.Equal(Stake, won.GetProperty("stakeCubes").GetInt32());
        Assert.Equal(0, won.GetProperty("rewardCubes").GetInt32());
        Assert.Equal(rewardCard, won.GetProperty("rewardCard").GetProperty("cardId").GetInt32());

        // Cubos, Elo y colección tal como los ve cada jugador.
        Assert.Equal(InitialCubes - Stake, await GetCubesAsync(loser));
        Assert.Equal(InitialCubes + Stake, await GetCubesAsync(winner));
        Assert.Equal(0, await GetEloAsync(loser));
        Assert.Equal(3, await GetEloAsync(winner));
        Assert.Contains(rewardCard, await GetCollectionCardIdsAsync(winner));

        // Estadísticas y saldo = suma del historial.
        Assert.Equal((0, 0, 1, 0), await factory.GetPlayerStatsAsync(loser.Id));
        Assert.Equal((3, 1, 0, 0), await factory.GetPlayerStatsAsync(winner.Id));
        await AssertBalanceMatchesHistoryAsync(loser, winner);
    }

    // ALTERNO: si el ganador ya tiene la carta sorteada, recibe 20 cubos en su lugar.
    [Fact]
    public async Task WhenTheWinnerAlreadyOwnsTheDrawnCard_HeGetsTwentyCubesInstead()
    {
        var (loser, winner, matchId) = await MatchTwoPlayersAsync();
        var commons = await factory.GetAvailableCardIdsAsync("Común");
        var ownedCard = commons.First(card => winner.CollectionCardIds.Contains(card));
        factory.Random.Enqueue(0, commons.IndexOf(ownedCard));

        Assert.Equal(HttpStatusCode.OK, (await SurrenderAsync(loser, matchId)).StatusCode);

        var won = await GetMatchAsync(winner, matchId);
        Assert.Equal(20, won.GetProperty("rewardCubes").GetInt32());
        Assert.Equal(JsonValueKind.Null, won.GetProperty("rewardCard").ValueKind);
        Assert.Equal(InitialCubes + Stake + 20, await GetCubesAsync(winner));
        Assert.Equal(winner.CollectionCardIds.Count, (await GetCollectionCardIdsAsync(winner)).Count);
        await AssertBalanceMatchesHistoryAsync(loser, winner);
    }

    // ALTERNO: si no hay cartas de la rareza sorteada en el catálogo, recibe 20 cubos.
    [Fact]
    public async Task WhenThereAreNoCardsOfTheDrawnRarity_TheWinnerGetsTwentyCubes()
    {
        var (loser, winner, matchId) = await MatchTwoPlayersAsync();
        factory.Random.Enqueue(99); // Legendaria: la factoría no tiene ninguna.

        Assert.Equal(HttpStatusCode.OK, (await SurrenderAsync(loser, matchId)).StatusCode);

        var won = await GetMatchAsync(winner, matchId);
        Assert.Equal(20, won.GetProperty("rewardCubes").GetInt32());
        Assert.Equal(InitialCubes + Stake + 20, await GetCubesAsync(winner));
    }

    // ERROR: el primero que se rinde pierde. Si el rival se rinde después, se le rechaza y ve
    // que ganó; no se aplica nada otra vez.
    [Fact]
    public async Task TheSecondPlayerToSurrender_IsRejected_AndSeesThatHeWon()
    {
        var (first, second, matchId) = await MatchTwoPlayersAsync();
        factory.Random.Enqueue(99);
        await SurrenderAsync(first, matchId);

        var late = await SurrenderAsync(second, matchId);

        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        var problem = await ReadAsync(late);
        Assert.Equal("match-already-finished", problem.GetProperty("code").GetString());
        Assert.Contains("ganaste", problem.GetProperty("detail").GetString());
        Assert.Equal("Won", (await GetMatchAsync(second, matchId)).GetProperty("outcome").GetString());
        Assert.Equal(3, await factory.CountMatchMovementsAsync(matchId)); // +4, -4 y +20
        Assert.Equal(InitialCubes - Stake, await GetCubesAsync(first));
    }

    // ALTERNO: rendirse dos veces (doble clic o reintento) devuelve el mismo resultado sin
    // aplicarlo de nuevo.
    [Fact]
    public async Task SurrenderingTwice_ReturnsTheSameResult_WithoutApplyingItAgain()
    {
        var (loser, winner, matchId) = await MatchTwoPlayersAsync();
        factory.Random.Enqueue(99);

        var first = await SurrenderAsync(loser, matchId);
        var again = await SurrenderAsync(loser, matchId);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("Lost", (await ReadAsync(again)).GetProperty("outcome").GetString());
        Assert.Equal(InitialCubes - Stake, await GetCubesAsync(loser));
        Assert.Equal(3, await factory.CountMatchMovementsAsync(matchId));
        Assert.Equal((0, 0, 1, 0), await factory.GetPlayerStatsAsync(loser.Id));
        Assert.Equal((3, 1, 0, 0), await factory.GetPlayerStatsAsync(winner.Id));
    }

    // ERROR: si los dos se rinden AL MISMO TIEMPO, la partida termina exactamente una vez:
    // uno pierde, el otro gana, y los cubos se mueven una sola vez.
    [Fact]
    public async Task BothPlayersSurrenderingAtTheSameTime_FinishTheMatchExactlyOnce()
    {
        var (first, second, matchId) = await MatchTwoPlayersAsync();
        factory.Random.Enqueue(99);

        var responses = await Task.WhenAll(SurrenderAsync(first, matchId), SurrenderAsync(second, matchId));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        var outcomes = new[]
        {
            (await GetMatchAsync(first, matchId)).GetProperty("outcome").GetString(),
            (await GetMatchAsync(second, matchId)).GetProperty("outcome").GetString(),
        };
        Assert.Contains("Won", outcomes);
        Assert.Contains("Lost", outcomes);
        Assert.Equal(3, await factory.CountMatchMovementsAsync(matchId));
        Assert.Equal(2 * InitialCubes + 20, await GetCubesAsync(first) + await GetCubesAsync(second));
        await AssertBalanceMatchesHistoryAsync(first, second);
    }

    // ÉXITO: al terminar la partida, los dos quedan libres para buscar otra (#135).
    [Fact]
    public async Task AfterTheMatchEnds_BothPlayersCanSearchAgain()
    {
        var (loser, winner, matchId) = await MatchTwoPlayersAsync();
        var before = await loser.Client.PostAsJsonAsync("/api/me/match-search", new { deckId = loser.DeckId });
        Assert.Equal(HttpStatusCode.Conflict, before.StatusCode);

        await SurrenderAsync(loser, matchId);

        var loserSearch = await loser.Client.PostAsJsonAsync("/api/me/match-search", new { deckId = loser.DeckId });
        Assert.Equal(HttpStatusCode.Created, loserSearch.StatusCode);
        await loser.Client.DeleteAsync("/api/me/match-search");
        var winnerSearch = await winner.Client.PostAsJsonAsync("/api/me/match-search", new { deckId = winner.DeckId });
        Assert.Equal(HttpStatusCode.Created, winnerSearch.StatusCode);
    }

    // ERROR: quien no juega la partida no puede verla ni rendirse en ella (#130).
    [Fact]
    public async Task APlayerWhoIsNotInTheMatch_CannotSeeItNorSurrender()
    {
        var (_, _, matchId) = await MatchTwoPlayersAsync();
        var outsider = await NewPlayerAsync();

        var get = await outsider.Client.GetAsync($"/api/me/matches/{matchId}");
        var surrender = await SurrenderAsync(outsider, matchId);

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, surrender.StatusCode);
        Assert.Equal("match-not-found", (await ReadAsync(surrender)).GetProperty("code").GetString());
    }

    // ÉXITO: mientras nadie se rinde, los dos ven la partida en curso con la apuesta de 4.
    [Fact]
    public async Task BeforeAnyoneSurrenders_BothSeeTheMatchInProgress()
    {
        var (first, second, matchId) = await MatchTwoPlayersAsync();

        var seenByFirst = await GetMatchAsync(first, matchId);
        var seenBySecond = await GetMatchAsync(second, matchId);

        Assert.Equal("Created", seenByFirst.GetProperty("status").GetString());
        Assert.Equal(Stake, seenByFirst.GetProperty("stake").GetInt32());
        Assert.Equal(JsonValueKind.Null, seenByFirst.GetProperty("outcome").ValueKind);
        Assert.Equal(second.Id, seenByFirst.GetProperty("rivalPlayerId").GetGuid());
        Assert.Equal(first.Id, seenBySecond.GetProperty("rivalPlayerId").GetGuid());
    }

    // ---------------------------------------------------- CACHÉ DE LA PARTIDA (ADR-010) ----

    // Consultar la partida guarda en la caché los datos fijos del tablero (preparación y cartas),
    // pero NUNCA el estado ni el resultado: cuando el rival se rinde, el otro lo ve en su siguiente
    // consulta aunque la entrada de la caché siga ahí, sin invalidar nada.
    [Fact]
    public async Task ConsultingTheMatch_CachesTheFixedBoard_ButNeverTheResult()
    {
        var (first, second, matchId) = await MatchTwoPlayersAsync();
        var cache = factory.Services.GetRequiredService<IDistributedCache>();

        var inProgress = await GetMatchAsync(first, matchId);
        var cached = await cache.GetStringAsync(DistributedMatchBoardCache.KeyFor(matchId));

        Assert.Equal("Created", inProgress.GetProperty("status").GetString());
        Assert.NotNull(cached);
        var entry = JsonDocument.Parse(cached).RootElement;
        Assert.Equal(matchId, entry.GetProperty("matchId").GetGuid());
        Assert.Equal(3, entry.GetProperty("locations").GetArrayLength());
        // Las cartas de los dos decks, sin repetir las que tengan en común.
        var deckCards = first.CollectionCardIds.Take(12).Union(second.CollectionCardIds.Take(12)).Count();
        Assert.Equal(deckCards, entry.GetProperty("cards").GetArrayLength());
        Assert.False(entry.TryGetProperty("status", out _));
        Assert.False(entry.TryGetProperty("winnerPlayerId", out _));

        factory.Random.Enqueue(99);
        Assert.Equal(HttpStatusCode.OK, (await SurrenderAsync(second, matchId)).StatusCode);

        var finished = await GetMatchAsync(first, matchId);
        Assert.Equal("Finished", finished.GetProperty("status").GetString());
        Assert.Equal("Won", finished.GetProperty("outcome").GetString());
        Assert.NotNull(await cache.GetStringAsync(DistributedMatchBoardCache.KeyFor(matchId)));
    }

    // Si la entrada no está (venció su TTL o se perdió la caché), la partida se arma desde
    // PostgreSQL y se ve exactamente igual (RNF-DIS-04).
    [Fact]
    public async Task WithoutTheCacheEntry_TheMatchIsRebuiltFromPostgreSql_AndLooksTheSame()
    {
        var (first, _, matchId) = await MatchTwoPlayersAsync();
        var cache = factory.Services.GetRequiredService<IDistributedCache>();
        var before = await GetMatchAsync(first, matchId);

        await cache.RemoveAsync(DistributedMatchBoardCache.KeyFor(matchId));
        var after = await GetMatchAsync(first, matchId);

        Assert.Equal(before.GetProperty("locations").GetRawText(), after.GetProperty("locations").GetRawText());
        Assert.Equal(
            before.GetProperty("me").GetProperty("hand").GetRawText(),
            after.GetProperty("me").GetProperty("hand").GetRawText());
        Assert.NotNull(await cache.GetStringAsync(DistributedMatchBoardCache.KeyFor(matchId)));
    }

    // -------------------------------------------------------------------- AYUDAS ----

    public sealed record Player(Guid Id, HttpClient Client, Guid DeckId, IReadOnlyList<int> CollectionCardIds);

    private async Task<(Player First, Player Second, Guid MatchId)> MatchTwoPlayersAsync()
    {
        var first = await NewPlayerAsync();
        var second = await NewPlayerAsync();
        await first.Client.PostAsJsonAsync("/api/me/match-search", new { deckId = first.DeckId });
        var response = await second.Client.PostAsJsonAsync("/api/me/match-search", new { deckId = second.DeckId });
        var search = await ReadAsync(response);
        Assert.Equal("MatchFound", search.GetProperty("status").GetString());
        return (first, second, search.GetProperty("matchId").GetGuid());
    }

    // Un jugador nuevo: inicia sesión (15 cartas y 1.000 cubos) y arma un deck con 12.
    private async Task<Player> NewPlayerAsync()
    {
        var client = factory.CreateClient();
        var signIn = await client.PostAsJsonAsync(
            "/api/auth/google",
            new { idToken = FakeGoogleProvider.ValidToken($"rendirse-{Guid.NewGuid():N}") });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        var body = await signIn.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());
        var playerId = body.GetProperty("player").GetProperty("id").GetGuid();

        var cardIds = await GetCollectionCardIdsAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/me/decks")
        {
            Content = JsonContent.Create(new { name = "Principal", cardIds = cardIds.Take(12).ToList() })
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var deck = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, deck.StatusCode);
        var deckId = (await deck.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        return new Player(playerId, client, deckId, cardIds);
    }

    private static Task<HttpResponseMessage> SurrenderAsync(Player player, Guid matchId) =>
        player.Client.PostAsync($"/api/me/matches/{matchId}/surrender", null);

    private static async Task<JsonElement> GetMatchAsync(Player player, Guid matchId)
    {
        var response = await player.Client.GetAsync($"/api/me/matches/{matchId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync(response);
    }

    private static async Task<int> GetCubesAsync(Player player) =>
        (await player.Client.GetFromJsonAsync<JsonElement>("/api/me/collection")).GetProperty("cubes").GetInt32();

    private static async Task<int> GetEloAsync(Player player) =>
        (await player.Client.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("elo").GetInt32();

    private static Task<List<int>> GetCollectionCardIdsAsync(Player player) =>
        GetCollectionCardIdsAsync(player.Client);

    private static async Task<List<int>> GetCollectionCardIdsAsync(HttpClient client)
    {
        var collection = await client.GetFromJsonAsync<JsonElement>("/api/me/collection");
        return collection.GetProperty("cards").EnumerateArray()
            .Select(card => card.GetProperty("cardId").GetInt32())
            .ToList();
    }

    private async Task AssertBalanceMatchesHistoryAsync(params Player[] players)
    {
        foreach (var player in players)
        {
            var (balance, movementsSum) = await factory.GetCubeLedgerAsync(player.Id);
            Assert.Equal(movementsSum, balance);
        }
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();
}
