using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PokeArena.Api.Shared.Observability;

namespace PokeArena.Tests;

// PRUEBAS DE LA BASE DE LOGGING Y ERRORES (Sprint 4, RNF-OBS-01, RNF-OBS-02 y RNF-API-03).
//
// No necesitan base de datos: levantan una API mínima en memoria (en un puerto libre de la
// máquina) con la MISMA configuración que usa Program.cs (AddObservability y UseObservability) y
// tres rutas de prueba: una que responde bien, una que lanza una excepción inesperada y una que
// lanza un error de solicitud inválida. Un proveedor de logs de prueba guarda lo que se escribe
// para poder revisarlo.
public class ObservabilityTests
{
    [Fact]
    public async Task RequestWithoutHeader_GeneratesCorrelationIdAndReturnsIt()
    {
        await using var host = await TestHost.StartAsync();

        var response = await host.Client.GetAsync("/ok");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var correlationId = HeaderValue(response);
        Assert.Equal(32, correlationId.Length);

        // El log escrito DENTRO del endpoint lleva el mismo identificador (RNF-OBS-02).
        var endpointLog = host.Logs.Entries.Single(entry => entry.Message == "Dentro del endpoint");
        Assert.Equal(correlationId, endpointLog.CorrelationId);
    }

    [Fact]
    public async Task RequestWithValidHeader_KeepsTheIncomingValue()
    {
        await using var host = await TestHost.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/ok");
        request.Headers.Add(CorrelationId.HeaderName, "balanceador-abc.123");

        var response = await host.Client.SendAsync(request);

        // Así una solicitud se puede seguir entre instancias y componentes (RNF-OBS-01).
        Assert.Equal("balanceador-abc.123", HeaderValue(response));
        Assert.Equal("balanceador-abc.123", host.Logs.Entries.Single(e => e.Message == "Dentro del endpoint").CorrelationId);
    }

    [Fact]
    public async Task RequestWithInvalidHeader_IsReplacedByANewOne()
    {
        await using var host = await TestHost.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/ok");
        // Espacios y signos: no es un formato permitido (podría usarse para engañar en los logs).
        request.Headers.TryAddWithoutValidation(CorrelationId.HeaderName, "valor no valido!");

        var response = await host.Client.SendAsync(request);

        var correlationId = HeaderValue(response);
        Assert.NotEqual("valor no valido!", correlationId);
        Assert.Equal(32, correlationId.Length);
    }

    [Fact]
    public async Task UnhandledException_Returns500ProblemDetailsWithoutLeakingTheCause()
    {
        await using var host = await TestHost.StartAsync();

        var response = await host.Client.GetAsync("/boom");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        Assert.Equal(500, root.GetProperty("status").GetInt32());
        Assert.Equal("urn:pokearena:error:internal-error", root.GetProperty("type").GetString());
        Assert.Equal("internal-error", root.GetProperty("code").GetString());

        // El identificador del cuerpo, el del encabezado y el del log son el mismo.
        var correlationId = HeaderValue(response);
        Assert.Equal(correlationId, root.GetProperty("correlationId").GetString());

        // Fuera de desarrollo, la causa real NO sale hacia el cliente.
        Assert.DoesNotContain("detalle secreto", body);

        // El equipo sí la ve en los logs: un Error con la excepción completa y el identificador.
        var errorLog = host.Logs.Entries.Single(entry => entry.Level == LogLevel.Error);
        Assert.NotNull(errorLog.Exception);
        Assert.Contains("detalle secreto", errorLog.Exception!.Message);
        Assert.Equal(correlationId, errorLog.CorrelationId);
    }

    [Fact]
    public async Task UnhandledException_InDevelopment_ExposesTheMessage()
    {
        await using var host = await TestHost.StartAsync(development: true);

        var response = await host.Client.GetAsync("/boom");

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("detalle secreto", body);
    }

    [Fact]
    public async Task BadRequestException_Returns400WithInvalidRequestCode()
    {
        await using var host = await TestHost.StartAsync();

        var response = await host.Client.GetAsync("/malo");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("invalid-request", json.RootElement.GetProperty("code").GetString());

        // Un error del cliente no es un Error del servidor: no debe llenar los logs de falsas alarmas.
        Assert.DoesNotContain(host.Logs.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task EveryRequest_WritesOneLineWithMethodPathStatusAndDuration()
    {
        await using var host = await TestHost.StartAsync();

        await host.Client.GetAsync("/ok");
        await host.Client.GetAsync("/boom");

        var lines = host.Logs.Entries
            .Where(entry => entry.Category == typeof(RequestLoggingMiddleware).FullName)
            .ToList();
        Assert.Equal(2, lines.Count);
        Assert.StartsWith("HTTP GET /ok respondió 200 en ", lines[0].Message);
        Assert.Equal(LogLevel.Information, lines[0].Level);

        // El 500 se registra como Warning aquí; el Error con la traza lo escribe el manejador.
        Assert.StartsWith("HTTP GET /boom respondió 500 en ", lines[1].Message);
        Assert.Equal(LogLevel.Warning, lines[1].Level);
        Assert.NotNull(lines[1].CorrelationId);
    }

    [Fact]
    public async Task StaticFiles_AreNotLogged()
    {
        await using var host = await TestHost.StartAsync();

        await host.Client.GetAsync("/uploads/cards/ejemplo.png");

        Assert.DoesNotContain(
            host.Logs.Entries,
            entry => entry.Category == typeof(RequestLoggingMiddleware).FullName);
    }

    [Fact]
    public async Task QueryString_IsNeverLogged()
    {
        await using var host = await TestHost.StartAsync();

        await host.Client.GetAsync("/ok?token=secreto-que-no-debe-salir");

        // Se revisan los logs propios: los de ASP.NET Core ("Request starting ...") los silencia
        // appsettings.json con Microsoft.AspNetCore en Warning, igual que en esta prueba.
        Assert.DoesNotContain(host.Logs.Entries, entry => entry.Message.Contains("secreto-que-no-debe-salir"));
    }

    private static string HeaderValue(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues(CorrelationId.HeaderName, out var values));
        return values!.Single();
    }

    // API mínima con la configuración real de observabilidad y rutas de prueba.
    private sealed class TestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private TestHost(WebApplication app, HttpClient client, LogRecorder logs)
        {
            _app = app;
            Client = client;
            Logs = logs;
        }

        public HttpClient Client { get; }

        public LogRecorder Logs { get; }

        public static async Task<TestHost> StartAsync(bool development = false)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = development ? Environments.Development : Environments.Production
            });

            // Puerto 0: el sistema operativo asigna uno libre, así las pruebas no chocan entre sí.
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.AddObservability();

            // Misma regla que appsettings.json: los logs de ASP.NET Core solo desde Warning.
            builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

            // El proveedor de prueba se agrega DESPUÉS de AddObservability, que limpia los proveedores.
            var logs = new LogRecorder();
            builder.Logging.AddProvider(logs);

            var app = builder.Build();
            app.UseObservability();

            app.MapGet("/ok", (ILoggerFactory loggers) =>
            {
                loggers.CreateLogger("Prueba").LogInformation("Dentro del endpoint");
                return Results.Ok(new { ok = true });
            });
            app.MapGet("/boom", (Func<IResult>)(() => throw new InvalidOperationException("detalle secreto de la base de datos")));
            app.MapGet("/malo", (Func<IResult>)(() => throw new BadHttpRequestException("Cuerpo JSON inválido", StatusCodes.Status400BadRequest)));
            app.MapGet("/uploads/cards/ejemplo.png", () => Results.Ok());

            await app.StartAsync();
            var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            return new TestHost(app, client, logs);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    // Guarda cada log con su nivel, mensaje, excepción y el CorrelationId de su ámbito.
    private sealed class LogRecorder : ILoggerProvider, ISupportExternalScope
    {
        private readonly List<LogEntry> _entries = new();
        private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

        public IReadOnlyList<LogEntry> Entries
        {
            get
            {
                lock (_entries)
                    return _entries.ToList();
            }
        }

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this, categoryName);

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(LogRecorder owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull =>
                owner._scopes.Push(state);

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                string? correlationId = null;
                owner._scopes.ForEachScope(
                    (scope, _) =>
                    {
                        if (scope is IEnumerable<KeyValuePair<string, object>> pairs)
                            foreach (var pair in pairs)
                                if (pair.Key == CorrelationId.LogKey)
                                    correlationId = pair.Value?.ToString();
                    },
                    state);

                lock (owner._entries)
                    owner._entries.Add(new LogEntry(category, logLevel, formatter(state, exception), exception, correlationId));
            }
        }
    }

    private sealed record LogEntry(
        string Category,
        LogLevel Level,
        string Message,
        Exception? Exception,
        string? CorrelationId);
}