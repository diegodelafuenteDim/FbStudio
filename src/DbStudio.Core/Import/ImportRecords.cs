namespace DbStudio.Core.Import;

/// <param name="StopOnError">Ante la primera fila que falla, se deshace todo. Si no, esa fila se saltea y se sigue.</param>
/// <param name="EmptyTableFirst">Borra las filas de la tabla antes de importar, en la misma transacción (si algo falla, vuelven).</param>
/// <param name="MatchingColumns">
/// Actualizar o agregar: la fila que ya está con esa clave se actualiza y la que no, se agrega. null o vacía: siempre se
/// agrega (INSERT).
/// </param>
/// <param name="CreateTableSql">
/// Importar a una tabla nueva: el CREATE TABLE, que se confirma antes de importar. Si la importación no se guarda (un
/// error, cancelar), la tabla se vuelve a borrar: no queda una tabla vacía a medias.
/// </param>
public sealed record ImportOptions(bool StopOnError = true, bool EmptyTableFirst = false, IReadOnlyList<string>? MatchingColumns = null,
    string? CreateTableSql = null);

/// <summary>Una fila que no entró: el renglón del archivo y lo que dijo el servidor.</summary>
public sealed record ImportRowError(long Row, string Message);

/// <param name="Inserted">Filas escritas: agregadas o, con <see cref="ImportOptions.MatchingColumns"/>, actualizadas o agregadas.</param>
/// <param name="Committed">Si los cambios quedaron guardados (no se deshicieron por un error o por cancelar).</param>
/// <param name="TableCreated">Se creó la tabla nueva y quedó, con lo importado.</param>
public sealed record ImportResult(long Inserted, long Deleted, IReadOnlyList<ImportRowError> Errors, long FailedRows, bool Committed, TimeSpan Elapsed,
    bool TableCreated = false);
