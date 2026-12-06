using System.Globalization;
using System.Text;

namespace PokeArena.Api.Modules.Catalog.Application;

// UTILIDADES DE TEXTO PARA LA BÚSQUEDA DE CARTAS.
// Antes vivían como funciones sueltas al final de Program.cs. Aquí tienen un lugar propio
// y pueden probarse sin levantar la API.
public static class CardSearchText
{
    // Quita las tildes ("Dragón" pasa a "Dragon"). Es lo mismo que hace PostgreSQL con
    // f_unaccent sobre la columna, así el texto buscado y el guardado se comparan igual.
    public static string RemoveAccents(string value) =>
        value.Normalize(NormalizationForm.FormD)
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            .Aggregate(new StringBuilder(), (builder, character) => builder.Append(character))
            .ToString()
            .Normalize(NormalizationForm.FormC);

    // Escapa los caracteres con significado especial en LIKE/ILIKE (\, % y _) para que se
    // busquen literalmente. Sin esto, buscar "_" devolvería todas las cartas.
    public static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\")
             .Replace("%", "\\%")
             .Replace("_", "\\_");

    // Prepara un texto para una coincidencia PARCIAL: sin tildes, escapado y entre comodines.
    public static string ToContainsPattern(string value) =>
        $"%{EscapeLike(RemoveAccents(value.Trim()))}%";

    // Prepara un texto para una coincidencia EXACTA (sin distinguir mayúsculas ni tildes).
    public static string ToExactPattern(string value) =>
        EscapeLike(RemoveAccents(value.Trim()));
}
