namespace DbStudio.Core.Sql;

/// <summary>
/// Renglón y columna (desde 1) de un error, como los informa el motor (<see cref="ISqlDialect.ErrorPosition"/>):
/// relativos al texto de la sentencia enviada.
/// </summary>
public readonly record struct SqlErrorPosition(int Line, int Column)
{
    /// <summary>Pasa la posición de la sentencia a la del texto completo del editor (la sentencia empieza en <paramref name="statementStart"/>).</summary>
    public SqlErrorPosition InDocument(string document, int statementStart)
    {
        var before = document.AsSpan(0, Math.Clamp(statementStart, 0, document.Length));
        var linesBefore = before.Count('\n');
        var lineStart = before.LastIndexOf('\n') + 1;
        var columnOffset = Line == 1 ? statementStart - lineStart : 0;
        return new SqlErrorPosition(Line + linesBefore, Column + columnOffset);
    }
}
