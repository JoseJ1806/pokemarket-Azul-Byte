using Microsoft.Extensions.Logging;
using PokeArena.Api.Shared.Observability;

namespace PokeArena.Tests;

// PROVEEDOR DE LOGS DE PRUEBA: guarda cada log con su nivel, su mensaje, su excepción, los valores
// de sus marcadores ({PlayerId}, {ErrorCode}...) y el CorrelationId de su ámbito. Sirve para
// comprobar que los módulos registran lo que dice ADR-008. Lo usan las pruebas unitarias (con
// LoggerFor<T>) y la API en memoria de las pruebas de integración (registrado como ILoggerProvider).
public sealed class RecordingLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly List<RecordedLog> entries = new();
    private IExternalScopeProvider scopes = new LoggerExternalScopeProvider();

    public IReadOnlyList<RecordedLog> Entries
    {
        get
        {
            lock (entries)
                return entries.ToList();
        }
    }

    public void Clear()
    {
        lock (entries)
            entries.Clear();
    }

    // Un ILogger<T> que escribe solo en este proveedor, para construir casos de uso a mano.
    public ILogger<T> LoggerFor<T>() =>
        LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(this)).CreateLogger<T>();

    public ILogger CreateLogger(string categoryName) => new RecordingLogger(this, categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => scopes = scopeProvider;

    public void Dispose()
    {
    }

    private sealed class RecordingLogger(RecordingLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner.scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            string? correlationId = null;
            owner.scopes.ForEachScope(
                (scope, _) =>
                {
                    if (scope is IEnumerable<KeyValuePair<string, object>> pairs)
                        foreach (var pair in pairs)
                            if (pair.Key == CorrelationId.LogKey)
                                correlationId = pair.Value?.ToString();
                },
                state);

            var properties = new Dictionary<string, object?>();
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
                foreach (var (key, value) in values)
                    properties[key] = value;

            lock (owner.entries)
                owner.entries.Add(new RecordedLog(
                    category, logLevel, formatter(state, exception), exception, correlationId, properties));
        }
    }
}

public sealed record RecordedLog(
    string Category,
    LogLevel Level,
    string Message,
    Exception? Exception,
    string? CorrelationId,
    IReadOnlyDictionary<string, object?> Properties)
{
    public object? this[string property] => Properties.GetValueOrDefault(property);
}
