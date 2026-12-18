namespace DbStudio.Core.Sql;

/// <summary>Un nombre del editor: el que está bajo el mouse o el cursor, y lo que tiene adelante con punto («t.ID»).</summary>
/// <param name="Name">Como lo guarda el motor: sin comillas, según el dialecto (Firebird, en mayúsculas); entre comillas, tal cual.</param>
/// <param name="Qualifier">Lo de antes del punto (un alias, una tabla o un paquete), o null.</param>
public sealed record SqlName(string Name, string? Qualifier, int Start, int Length);

/// <summary>Ctrl+clic y F12 (F-32): qué nombre hay en un lugar del texto y a qué tabla apunta un alias.</summary>
public static class SqlNavigation
{
    /// <summary>El nombre que contiene a <paramref name="offset"/> (o termina justo ahí); null en un texto, un comentario o un signo.</summary>
    public static SqlName? NameAt(ISqlDialect dialect, string text, int offset)
    {
        var tokens = SqlLexer.Tokenize(dialect, text).ToList();
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (offset < t.Start || offset > t.End) continue;
            if (t.Kind is not (SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier))
            {
                // Justo al final de un nombre y al principio de un signo: vale el nombre.
                if (offset == t.Start && i > 0 && tokens[i - 1].End == offset && tokens[i - 1].Kind is SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier)
                    return Build(dialect, tokens, i - 1);
                continue;
            }
            return Build(dialect, tokens, i);
        }
        return null;
    }

    private static SqlName Build(ISqlDialect dialect, List<SqlToken> tokens, int i)
    {
        var t = tokens[i];
        string? qualifier = null;
        if (i >= 2 && tokens[i - 1] is { Kind: SqlTokenKind.Symbol, Text: "." } dot && dot.Start == tokens[i - 2].End && dot.End == t.Start
            && tokens[i - 2].Kind is SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier)
            qualifier = Stored(dialect, tokens[i - 2]);
        return new SqlName(Stored(dialect, t), qualifier, t.Start, t.Length);
    }

    private static string Stored(ISqlDialect dialect, SqlToken t) => t.Kind == SqlTokenKind.QuotedIdentifier
        ? t.Text[1..^1].Replace("\"\"", "\"")
        : dialect.StoredName(t.Text);

    private static bool IsName(SqlToken t) => t.Kind is SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier;

    /// <summary>«schema.objeto» como lo reciben las lecturas por nombre (<see cref="Metadata.DbObject.Key"/>).</summary>
    private static string Qualified(ISqlDialect dialect, string schema, string name) => $"{dialect.Quote(schema)}.{dialect.Quote(name)}";

    /// <summary>
    /// Lo que se busca en la base, en orden, para Ctrl+clic o F12 sobre <paramref name="name"/> (F-32): un alias lleva a
    /// su tabla; «TABLA.COLUMNA» y «PAQUETE.RUTINA», a lo de adelante. Con schemas (<see cref="ISqlDialect.HasSchemas"/>),
    /// «schema.tabla» es la tabla, con el cursor sobre cualquiera de las dos partes; si no hay una así, lo de adelante
    /// (la tabla de «tabla.columna», o el schema).
    /// </summary>
    /// <returns>Los nombres como los reciben las lecturas por nombre; el primero es el que se muestra al buscar.</returns>
    public static IReadOnlyList<string> Targets(ISqlDialect dialect, string text, int offset, SqlName name)
    {
        if (name.Qualifier is { } q)
        {
            if (TableOfAlias(dialect, text, offset, q) is { } aliased) return [aliased];
            return dialect.HasSchemas ? [Qualified(dialect, q, name.Name), q] : [q];
        }
        if (TableOfAlias(dialect, text, offset, name.Name) is { } table) return [table];
        if (dialect.HasSchemas && Following(dialect, text, name) is { } next) return [Qualified(dialect, name.Name, next), name.Name];
        return [name.Name];
    }

    /// <summary>Lo que sigue pegado a un nombre con punto («cambios» en «auditoria.cambios», con el cursor en «auditoria»), o null.</summary>
    private static string? Following(ISqlDialect dialect, string text, SqlName name)
    {
        var tokens = SqlLexer.Tokenize(dialect, text).ToList();
        var i = tokens.FindIndex(t => t.Start == name.Start && IsName(t));
        if (i < 0 || i + 2 >= tokens.Count) return null;
        var (dot, next) = (tokens[i + 1], tokens[i + 2]);
        return dot is { Kind: SqlTokenKind.Symbol, Text: "." } && dot.Start == tokens[i].End && next.Start == dot.End && IsName(next)
            ? Stored(dialect, next)
            : null;
    }

    /// <summary>
    /// La tabla de un alias («t» en «FROM TURNOS t» o «JOIN TURNOS AS t»), mirando la sentencia donde está el nombre;
    /// null si no es un alias. <paramref name="alias"/> como lo devuelve <see cref="NameAt"/>. Con schemas, la tabla de
    /// «FROM auditoria.cambios c» sale con su schema («auditoria.cambios», como la recibe la lectura por nombre).
    /// </summary>
    public static string? TableOfAlias(ISqlDialect dialect, string text, int offset, string alias)
    {
        var statement = SqlScriptSplitter.AtCaret(dialect, text, offset)?.Text ?? text;
        var tokens = SqlLexer.Tokenize(dialect, statement).ToList();
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (!tokens[i].IsWord("FROM") && !tokens[i].IsWord("JOIN")) continue;
            var table = tokens[i + 1];
            if (table.Kind is not (SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier)) continue;
            var j = i + 2;
            var name = Stored(dialect, table);
            if (dialect.HasSchemas && j + 1 < tokens.Count && tokens[j] is { Kind: SqlTokenKind.Symbol, Text: "." } && IsName(tokens[j + 1]))
            {
                name = Qualified(dialect, name, Stored(dialect, tokens[j + 1]));
                j += 2;
            }
            if (j < tokens.Count && tokens[j].IsWord("AS")) j++;
            if (j < tokens.Count && tokens[j].Kind is SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier && Stored(dialect, tokens[j]) == alias
                && !dialect.IsCompletionKeyword(tokens[j].Text))
                return name;
        }
        return null;
    }
}
