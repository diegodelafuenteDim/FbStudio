using DbStudio.Core.Data;
using DbStudio.Core.Profiles;
using DbStudio.Core.Results;

namespace DbStudio.Core.Engine;

/// <summary>
/// La conexión de la pestaña «Datos»: lee una tabla de a páginas, cuenta y busca valores distintos, y aplica los cambios
/// de la grilla todos juntos (o entran todos o ninguno).
/// </summary>
public interface ITableDataSession : IAsyncDisposable
{
    ConnectionProfile Profile { get; }

    /// <summary>Cuánto espera «Aplicar» por un registro bloqueado antes de fallar.</summary>
    TimeSpan LockTimeout { get; set; }

    /// <summary>
    /// Trae <paramref name="count"/> filas desde <paramref name="offset"/>. Con <paramref name="after"/> (la última fila
    /// traída) pide las que siguen por la clave, si el orden lo permite.
    /// </summary>
    Task<TablePage> ReadPageAsync(TableQuery query, int offset, int count, IReadOnlyList<object?>? after = null, CancellationToken ct = default);

    Task<List<ValueCount>> DistinctAsync(TableQuery query, int column, int limit, CancellationToken ct = default);
    Task<long> CountAsync(TableQuery query, CancellationToken ct = default);
    Task<ApplyResult> ApplyAsync(IReadOnlyList<ChangeStatement> statements, CancellationToken ct = default);
}
