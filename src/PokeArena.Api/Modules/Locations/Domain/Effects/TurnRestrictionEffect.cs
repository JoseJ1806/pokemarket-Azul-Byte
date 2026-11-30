using System.Text.Json;

namespace PokeArena.Api.Modules.Locations.Domain.Effects;

// Restricción por turno: en esos turnos no se pueden jugar cartas aquí. Ej: {"turnos":[1,2]}
// Pendiente de confirmar con el profesor: hoy se permite restringir los 6 turnos.
public sealed class TurnRestrictionEffect : ILocationEffectType
{
    public const string EffectName = "RestriccionPorTurno";

    public string Name => EffectName;

    public EffectValidation Validate(JsonElement parameters)
    {
        if (!parameters.TryGetProperty("turnos", out var list) || list.ValueKind != JsonValueKind.Array)
            return EffectValidation.Invalid("RestriccionPorTurno requiere turnos, una lista de números de turno.");

        var turns = new SortedSet<int>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number
                || !item.TryGetInt32(out var turn)
                || turn < 1
                || turn > LocationRules.TotalTurns)
                return EffectValidation.Invalid($"Cada turno debe ser un entero entre 1 y {LocationRules.TotalTurns}.");

            if (!turns.Add(turn))
                return EffectValidation.Invalid("turnos no puede repetir un turno.");
        }

        if (turns.Count == 0)
            return EffectValidation.Invalid("turnos debe incluir al menos un turno.");

        return EffectValidation.Valid(JsonSerializer.Serialize(new { turnos = turns }));
    }

    // Turnos restringidos de una ubicación YA GUARDADA: los de su efecto RestriccionPorTurno,
    // ordenados, o ninguno si tiene otro efecto o no tiene efecto. Lo usa el módulo Partida para
    // saber si una ubicación permite jugar cartas (US #129). Los parámetros se validaron al crear
    // la ubicación; si aun así no se pueden leer, se tratan como sin restricción.
    public static IReadOnlyList<int> RestrictedTurns(string? effectType, string? effectParameters)
    {
        if (effectType != EffectName || string.IsNullOrWhiteSpace(effectParameters))
            return [];

        try
        {
            using var document = JsonDocument.Parse(effectParameters);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("turnos", out var list)
                || list.ValueKind != JsonValueKind.Array)
                return [];

            return list.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out _))
                .Select(item => item.GetInt32())
                .Where(turn => turn is >= 1 and <= LocationRules.TotalTurns)
                .Distinct()
                .Order()
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }
}