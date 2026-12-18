namespace DbStudio.Core.Sql;

public enum StatementKind
{
    Empty,
    Select,
    Dml,
    Ddl,
    Execute,
    Transaction,
    Other,

    /// <summary>Una orden de isql (SET BAIL, SET NAMES, INPUT…): no es SQL y no va al servidor (D-120).</summary>
    Isql,
}

/// <param name="Kind">Tipo de sentencia según su primera palabra clave.</param>
/// <param name="Keyword">Primera palabra clave (o dos, p. ej. "EXECUTE BLOCK", "UPDATE OR").</param>
/// <param name="AffectsAllRows">UPDATE o DELETE sin WHERE en el nivel principal.</param>
/// <param name="ChangesSequences">
/// Mueve una secuencia (en Firebird, NEXT VALUE FOR o GEN_ID con un paso distinto de 0), y eso no lo deshace la
/// transacción (ni la de solo lectura).
/// </param>
public sealed record StatementInfo(StatementKind Kind, string Keyword, bool AffectsAllRows, bool ChangesSequences = false)
{
    public bool Modifies => Kind is StatementKind.Dml or StatementKind.Ddl or StatementKind.Execute;

    /// <summary>La orden de isql, si <see cref="Kind"/> es <see cref="StatementKind.Isql"/>.</summary>
    public IsqlCommand? Isql { get; init; }
}

/// <summary>
/// El objeto que crea o modifica un CREATE / ALTER (<see cref="StatementClassifier.DdlObject"/>), con los nombres como
/// los guarda el motor.
/// </summary>
/// <param name="Schema">El schema escrito delante del nombre; null si no lo escribe o el motor no tiene schemas.</param>
/// <param name="TableSchema">En un trigger con schemas: el schema de la tabla del ON (el del trigger).</param>
/// <param name="Table">En un trigger con schemas: la tabla del ON.</param>
public sealed record DdlTargetName(string ObjectType, string? Schema, string Name, string? TableSchema = null, string? Table = null);

/// <summary>
/// Qué clase de sentencia es, por sus primeras palabras. Lo común a los motores está acá; lo propio de cada uno (sus
/// sentencias, las órdenes del cliente de consola, las secuencias) se lo pregunta al dialecto.
/// </summary>
public static class StatementClassifier
{
    private static readonly HashSet<string> Ddl = new(StringComparer.OrdinalIgnoreCase)
    {
        "CREATE", "ALTER", "DROP", "COMMENT", "GRANT", "REVOKE",
    };

    public static StatementInfo Classify(ISqlDialect dialect, string sql)
    {
        var tokens = SqlLexer.Tokenize(dialect, sql).ToList();
        if (tokens.Count == 0) return new StatementInfo(StatementKind.Empty, "", false);

        if (dialect.ParseClientCommand(sql, tokens) is { } isql) return new StatementInfo(StatementKind.Isql, isql.Name, false) { Isql = isql };

        var first = tokens[0].Text.ToUpperInvariant();
        var second = tokens.Count > 1 ? tokens[1].Text.ToUpperInvariant() : "";

        var info = dialect.ClassifyOwnStatement(tokens) ?? first switch
        {
            // En Firebird un WITH (CTE) siempre encabeza un SELECT.
            "SELECT" or "WITH" => new StatementInfo(StatementKind.Select, first, false),
            "INSERT" => new StatementInfo(StatementKind.Dml, first, false),
            "MERGE" => new StatementInfo(StatementKind.Dml, first, MergeDeletesAllMatched(tokens)),
            "UPDATE" or "DELETE" => new StatementInfo(StatementKind.Dml, first, !HasTopLevelWhere(tokens)),
            "COMMIT" or "SAVEPOINT" => new StatementInfo(StatementKind.Transaction, first, false),
            // ROLLBACK [WORK] TO [SAVEPOINT] x vuelve hasta el savepoint; ROLLBACK solo deshace toda la transacción.
            "ROLLBACK" => new StatementInfo(StatementKind.Transaction, IsRollbackToSavepoint(tokens) ? "ROLLBACK TO SAVEPOINT" : first, false),
            "RELEASE" => new StatementInfo(StatementKind.Transaction, "RELEASE SAVEPOINT", false),
            "SET" when second == "TRANSACTION" => new StatementInfo(StatementKind.Transaction, "SET TRANSACTION", false),
            _ when Ddl.Contains(first) => new StatementInfo(StatementKind.Ddl, first, false),
            _ => new StatementInfo(StatementKind.Other, first, false),
        };
        return dialect.ChangesSequences(tokens) ? info with { ChangesSequences = true } : info;
    }

    private static bool IsRollbackToSavepoint(List<SqlToken> tokens)
    {
        var i = 1;
        if (i < tokens.Count && tokens[i].IsWord("WORK")) i++;
        return i < tokens.Count && tokens[i].IsWord("TO");
    }

    /// <summary>«WHEN MATCHED THEN DELETE» sin «AND …»: borra todo lo que el ON hace coincidir (con ON 1 = 1, todo).</summary>
    private static bool MergeDeletesAllMatched(List<SqlToken> tokens)
    {
        for (var i = 0; i + 3 < tokens.Count; i++)
            if (tokens[i].IsWord("WHEN") && tokens[i + 1].IsWord("MATCHED") && tokens[i + 2].IsWord("THEN") && tokens[i + 3].IsWord("DELETE"))
                return true;
        return false;
    }

    /// <summary>
    /// Objeto que crea o modifica un CREATE / ALTER / RECREATE / CREATE OR ALTER / CREATE OR REPLACE: tipo ("PROCEDURE")
    /// y nombre tal como queda en el catálogo (sin comillas, como lo guarda el motor; entre comillas, tal cual).
    /// </summary>
    public static (string ObjectType, string Name)? DdlTarget(ISqlDialect dialect, string sql) =>
        DdlObject(dialect, sql) is { } target ? (target.ObjectType, target.Name) : null;

    /// <summary>
    /// Como <see cref="DdlTarget"/>, con el schema si la sentencia lo escribe («CREATE OR REPLACE FUNCTION auditoria.f…»)
    /// y, en un trigger, la tabla del ON con su schema. Sin schemas (<see cref="ISqlDialect.HasSchemas"/>), los dos quedan
    /// null y el nombre es el de siempre.
    /// </summary>
    public static DdlTargetName? DdlObject(ISqlDialect dialect, string sql)
    {
        // Con schemas se mira más lejos: la tabla de un trigger va después de los eventos («… ON auditoria.cambios»).
        var tokens = SqlLexer.Tokenize(dialect, sql).Take(dialect.HasSchemas ? 400 : 8).ToList();
        var i = 0;
        // OR REPLACE es de PostgreSQL; en Firebird no es SQL válido.
        while (i < tokens.Count && (tokens[i].IsWord("CREATE") || tokens[i].IsWord("OR") || tokens[i].IsWord("ALTER") || tokens[i].IsWord("RECREATE")
                                    || (i > 0 && tokens[i - 1].IsWord("OR") && tokens[i].IsWord("REPLACE")))) i++;
        if (i == 0 || i + 1 >= tokens.Count || tokens[i].Kind != SqlTokenKind.Word) return null;
        var type = tokens[i].Text.ToUpperInvariant();
        if (Stored(dialect, tokens[i + 1]) is not { } name) return null;
        if (!dialect.HasSchemas) return new DdlTargetName(type, null, name);
        var (schema, objectName, next) = Qualified(dialect, tokens, i + 1);
        if (type != "TRIGGER") return new DdlTargetName(type, schema, objectName!);
        for (var k = next; k + 1 < tokens.Count; k++)
        {
            if (!tokens[k].IsWord("ON")) continue;
            var (tableSchema, table, _) = Qualified(dialect, tokens, k + 1);
            return new DdlTargetName(type, null, objectName!, tableSchema, table);
        }
        return new DdlTargetName(type, null, objectName!);
    }

    /// <summary>«nombre» o «schema.nombre» desde la posición <paramref name="at"/>: las partes y dónde sigue la sentencia.</summary>
    private static (string? Schema, string? Name, int Next) Qualified(ISqlDialect dialect, List<SqlToken> tokens, int at)
    {
        var first = at < tokens.Count ? Stored(dialect, tokens[at]) : null;
        if (first is not null && at + 2 < tokens.Count && tokens[at + 1] is { Kind: SqlTokenKind.Symbol, Text: "." }
            && Stored(dialect, tokens[at + 2]) is { } second)
            return (first, second, at + 3);
        return (null, first, at + 1);
    }

    /// <summary>Un nombre como lo guarda el motor: sin comillas, según el dialecto; entre comillas, tal cual. Null si no es un nombre.</summary>
    private static string? Stored(ISqlDialect dialect, SqlToken t) => t.Kind switch
    {
        SqlTokenKind.Word => dialect.StoredName(t.Text),
        SqlTokenKind.QuotedIdentifier => t.Text[1..^1].Replace("\"\"", "\""),
        _ => null,
    };

    /// <summary>
    /// Primera tabla del FROM principal de un SELECT (para proponer la tabla destino de un script INSERT): sin comillas,
    /// como la guarda el motor; entre comillas, tal cual. Con schemas (<see cref="ISqlDialect.HasSchemas"/>), «schema.tabla»
    /// con cada parte así («auditoria.cambios», «"Mi Schema"."Tabla"»).
    /// </summary>
    public static string? MainTable(ISqlDialect dialect, string? sql)
    {
        if (sql is null) return null;
        var tokens = SqlLexer.Tokenize(dialect, sql).ToList();
        var depth = 0;
        for (var i = 0; i < tokens.Count - 1; i++)
        {
            var t = tokens[i];
            if (t.Kind == SqlTokenKind.Symbol && t.Text == "(") depth++;
            else if (t.Kind == SqlTokenKind.Symbol && t.Text == ")") depth--;
            else if (depth == 0 && t.IsWord("FROM"))
            {
                if (Written(dialect, tokens[i + 1]) is not { } first) return null;
                if (dialect.HasSchemas && i + 3 < tokens.Count && tokens[i + 2] is { Kind: SqlTokenKind.Symbol, Text: "." }
                    && Written(dialect, tokens[i + 3]) is { } table)
                    return first + "." + table;
                return first;
            }
        }
        return null;

        static string? Written(ISqlDialect dialect, SqlToken t) => t.Kind switch
        {
            SqlTokenKind.Word => dialect.StoredName(t.Text),
            SqlTokenKind.QuotedIdentifier => t.Text,
            _ => null,
        };
    }

    private static bool HasTopLevelWhere(List<SqlToken> tokens)
    {
        var depth = 0;
        foreach (var t in tokens)
        {
            if (t.Kind == SqlTokenKind.Symbol && t.Text == "(") depth++;
            else if (t.Kind == SqlTokenKind.Symbol && t.Text == ")") depth--;
            else if (depth == 0 && t.IsWord("WHERE")) return true;
        }
        return false;
    }
}
