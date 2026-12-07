namespace PokeArena.Api.Shared.Configuration;

public static class RequiredSecretValidator
{
    private static readonly IReadOnlyDictionary<string, string> RequiredKeys =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ConnectionStrings:DefaultConnection"] = "cadena de conexion a PostgreSQL",
            ["Jwt:SigningKey"] = "clave de firma de JWT",
            ["Cache:Redis:Configuration"] = "configuracion de Redis",
            ["Partners:Delivery:SigningKey"] = "clave de firma de mensajes B2B"
        };

    public static void Validate(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var missing = RequiredKeys
            .Where(required => string.IsNullOrWhiteSpace(configuration[required.Key]))
            .Select(required => required.Value)
            .ToArray();

        if (missing.Length == 0)
            return;

        throw new InvalidOperationException(
            "No se puede iniciar PokeArena: faltan secretos obligatorios: " +
            string.Join(", ", missing) +
            ". Configurelos con Key Vault, user-secrets o variables de entorno.");
    }
}
