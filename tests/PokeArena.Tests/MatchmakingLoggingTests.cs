using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PokeArena.Api.Shared.Observability;

namespace PokeArena.Tests;

// PRUEBAS DE INTEGRACIÓN de los logs y los errores de Emparejamiento y Partida (Sprint 4, ADR-008).
//
// Usan la misma API en memoria que las pruebas del emparejamiento, con un proveedor de logs de
// prueba (RecordingLoggerProvider) que guarda lo que escribe la API. Cada solicitud manda su
// propio X-Correlation-Id, para comprobar que los logs de los casos de uso lo llevan (RNF-OBS-02).
[Collection("Matchmaking API")]
public class MatchmakingLoggingTests(MatchmakingApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    // Un rechazo de negocio deja UNA línea de nivel Information con su código, no un Error.
    [Fact]
    public async Task ARejectedSearch_LeavesOneInformationLog_WithItsCodeAndTheCorrelationId()
    {
        var player = await NewPlayerAsync();
        factory.Logs.Clear();

        var response = await SendAsync(player, HttpMethod.Post, "/api/me/match-search", "p4-rechazo", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var log = Assert.Single(LogsOf("SearchMatchUseCase"));
        Assert.Equal(LogLevel.Information, log.Level);
        Assert.Equal("deck-required", log["ErrorCode"]);
        Assert.Equal("p4-rechazo", log.CorrelationId);
        Assert.DoesNotContain(factory.Logs.Entries, entry => entry.Level >= LogLevel.Error);
    }

    // Un cuerpo mal formado lo responde el manejador global: 400 invalid-request, con el
    // identificador de correlación para reportarlo.
    [Fact]
    public async Task AMalformedDeckId_IsAnInvalidRequest_WithItsCorrelationId()
    {
        var player = await NewPlayerAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/me/match-search")
        {
            Content = new StringContent("""{ "deckId": "no-es-un-guid" }""", Encoding.UTF8, "application/json")
        };
        request.Headers.Add(CorrelationId.HeaderName, "p4-mal-formado");

        var response = await player.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(GlobalExceptionHandler.InvalidRequestCode, problem.GetProperty("code").GetString());
        Assert.Equal("p4-mal-formado", problem.GetProperty("correlationId").GetString());
    }

    // Emparejar y crear la partida quedan registrados con el identificador de la solicitud que
    // los provocó, así se sigue lo que pasó entre los módulos Emparejamiento y Partida.
    [Fact]
    public async Task PairingAndCreatingTheMatch_AreLogged_WithTheCorrelationIdOfTheRequest()
    {
        var first = await NewPlayerAsync();
        var second = await NewPlayerAsync();
        await SendAsync(first, HttpMethod.Post, "/api/me/match-search", "p4-primero", new { deckId = first.DeckId });

        var response = await SendAsync(second, HttpMethod.Post, "/api/me/match-search", "p4-empareja", new { deckId = second.DeckId });
        var matchId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("matchId").GetGuid();

        var paired = Assert.Single(LogsOf("MatchmakingPairing"), log => log.Properties.ContainsKey("RivalSearchId"));
        Assert.Equal("p4-empareja", paired.CorrelationId);
        var created = Assert.Single(LogsOf("StartMatchUseCase"));
        Assert.Equal(matchId, created["MatchId"]);
        Assert.Equal("p4-empareja", created.CorrelationId);
        Assert.Contains(LogsOf("MatchmakingPairing"), log => Equals(log["MatchId"], matchId));
    }

    // Rendirse deja una línea con el ganador y lo que recibió. Los logs de Emparejamiento y Partida
    // nunca llevan correos ni el orden de los decks (ADR-008: sin datos sensibles).
    [Fact]
    public async Task Surrendering_LogsTheWinner_AndNoLogHasEmailsNorDeckOrders()
    {
        var first = await NewPlayerAsync();
        var second = await NewPlayerAsync();
        await SendAsync(first, HttpMethod.Post, "/api/me/match-search", "p4-a", new { deckId = first.DeckId });
        var found = await SendAsync(second, HttpMethod.Post, "/api/me/match-search", "p4-b", new { deckId = second.DeckId });
        var matchId = (await found.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("matchId").GetGuid();
        factory.Random.Enqueue(99); // Legendaria: sin cartas, el ganador recibe 20 cubos.

        var surrender = await SendAsync(first, HttpMethod.Post, $"/api/me/matches/{matchId}/surrender", "p4-rendirse", null);

        Assert.Equal(HttpStatusCode.OK, surrender.StatusCode);
        var finished = Assert.Single(LogsOf("SurrenderMatchUseCase"));
        Assert.Equal(first.Id, finished["PlayerId"]);
        Assert.Equal(second.Id, finished["WinnerPlayerId"]);
        Assert.Equal(20, finished["RewardCubes"]);
        Assert.Equal("p4-rendirse", finished.CorrelationId);

        var moduleLogs = factory.Logs.Entries
            .Where(log => log.Category.Contains(".Matchmaking.") || log.Category.Contains(".Matches."))
            .ToList();
        Assert.NotEmpty(moduleLogs);
        Assert.DoesNotContain(moduleLogs, log => log.Message.Contains('@'));
        Assert.DoesNotContain(moduleLogs, log => log.Properties.Keys.Any(key => key.Contains("DeckOrder")));
    }

    // -------------------------------------------------------------------- AYUDAS ----

    public sealed record Player(Guid Id, HttpClient Client, Guid DeckId);

    private IEnumerable<RecordedLog> LogsOf(string useCase) =>
        factory.Logs.Entries.Where(log => log.Category.EndsWith("." + useCase, StringComparison.Ordinal));

    private static async Task<HttpResponseMessage> SendAsync(
        Player player,
        HttpMethod method,
        string path,
        string correlationId,
        object? body)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add(CorrelationId.HeaderName, correlationId);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await player.Client.SendAsync(request);
    }

    // Un jugador nuevo: inicia sesión (15 cartas y 1.000 cubos) y arma un deck con 12.
    private async Task<Player> NewPlayerAsync()
    {
        var client = factory.CreateClient();
        var signIn = await client.PostAsJsonAsync(
            "/api/auth/google",
            new { idToken = FakeGoogleProvider.ValidToken($"logs-{Guid.NewGuid():N}") });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        var body = await signIn.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());
        var playerId = body.GetProperty("player").GetProperty("id").GetGuid();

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
        var deckId = (await deck.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        return new Player(playerId, client, deckId);
    }
}
