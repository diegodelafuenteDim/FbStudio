namespace DbStudio.Core.Sql;

/// <summary>
/// Textos SQL que son iguales en todos los motores. Las comillas de los nombres y las palabras reservadas dependen del
/// motor: las da el dialecto (<see cref="ISqlDialect.Quote"/>).
/// </summary>
public static class SqlIdentifier
{
    /// <summary>Literal de texto SQL con las comillas simples duplicadas.</summary>
    public static string Literal(string text) => "'" + text.Replace("'", "''") + "'";

    /// <summary>Para poner un nombre dentro de un comentario «-- …»: sin saltos de línea.</summary>
    public static string OneLine(string text) => text.ReplaceLineEndings(" ");
}
