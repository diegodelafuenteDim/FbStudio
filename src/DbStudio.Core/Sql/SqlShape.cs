using System.Text.RegularExpressions;

namespace DbStudio.Core.Sql;

/// <summary>
/// La forma de una sentencia, para agrupar las que son la misma consulta (el análisis del trace) y para sacar los valores
/// del SQL que sale por el conector MCP (<see cref="ValueRedactor"/>).
/// </summary>
public static partial class SqlShape
{
    /// <summary>
    /// La clave de una sentencia: el SQL sin espacios de más y, con <paramref name="unifyValues"/>, con los números y
    /// los textos cambiados por «?» (así «WHERE ID = 1» y «WHERE ID = 2» son la misma consulta, aunque el programa no
    /// use parámetros).
    /// </summary>
    public static string Key(string sql, bool unifyValues)
    {
        var text = Spaces().Replace(sql, " ").Trim();
        if (!unifyValues) return text;
        text = StringLiteral().Replace(text, "?");
        text = NumberLiteral().Replace(text, "?");
        return InList().Replace(text, "IN (?)");
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"'(?:[^']|'')*'")]
    private static partial Regex StringLiteral();

    // Números sueltos (no los que forman parte de un nombre, como TABLA_2 o RDB$PRIMARY2).
    [GeneratedRegex(@"(?<![\w$])-?\d+(?:\.\d+)?(?![\w$])")]
    private static partial Regex NumberLiteral();

    [GeneratedRegex(@"\bIN\s*\(\s*\?(?:\s*,\s*\?)*\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex InList();
}
