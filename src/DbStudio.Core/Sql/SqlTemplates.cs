namespace DbStudio.Core.Sql;

/// <summary>Una plantilla del editor (F-32): se escribe la abreviatura y Tab, o se elige con Ctrl+J.</summary>
/// <param name="Text">El texto; <see cref="SqlTemplates.Cursor"/> marca dónde queda el cursor.</param>
public sealed record SqlTemplate(string Abbreviation, string Name, string Text);

/// <summary>
/// Cómo se usan las plantillas en el editor. Las de fábrica son del motor (<see cref="ISqlDialect.Templates"/>); las
/// propias, de las opciones.
/// </summary>
public static class SqlTemplates
{
    public const string Cursor = "${cursor}";

    /// <summary>La plantilla de esa abreviatura (sin distinguir mayúsculas).</summary>
    public static SqlTemplate? Find(IEnumerable<SqlTemplate> templates, string abbreviation) =>
        templates.FirstOrDefault(t => string.Equals(t.Abbreviation, abbreviation, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// El texto a insertar y dónde queda el cursor: los renglones siguientes llevan la sangría del renglón donde se
    /// inserta, y el fin de renglón el del documento.
    /// </summary>
    public static (string Text, int Caret) Expand(SqlTemplate template, string lineIndent = "", string newLine = "\n")
    {
        var text = template.Text.Replace("\r\n", "\n").Replace("\n", newLine + lineIndent);
        var caret = text.IndexOf(Cursor, StringComparison.Ordinal);
        if (caret < 0) return (text, text.Length);
        return (text.Remove(caret, Cursor.Length), caret);
    }

    /// <summary>La palabra justo antes del cursor (lo que se compara con las abreviaturas).</summary>
    public static (string Word, int Start) WordBefore(string text, int caret)
    {
        var start = caret;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] is '_' or '$')) start--;
        return (text[start..caret], start);
    }
}
