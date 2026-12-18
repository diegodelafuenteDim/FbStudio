using DbStudio.Core.Diagrams;
using DbStudio.Core.Metadata;
using DbStudio.Core.Profiles;

namespace DbStudio.Core.Engine;

/// <summary>
/// La lectura de la estructura de una base: objetos, columnas, DDL, dependencias, búsqueda y el esquema completo. La
/// usan el árbol, el editor, los diagramas, las áreas, la búsqueda, el script de la base y la comparación.
/// </summary>
/// <remarks>
/// Las lecturas por nombre (<see cref="FindObjectAsync"/>, <see cref="LoadColumnsAsync"/>, <see cref="ViewEditInfoAsync"/>,
/// <see cref="ColumnUsageAsync"/>) reciben <see cref="DbObject.Key"/>: en Firebird el nombre tal cual; en un motor con
/// schemas, el nombre como se escribe en SQL, con el schema adelante si hace falta. Los nombres que devuelven las
/// dependencias, la búsqueda y el grafo de FK tienen esa misma forma, y <see cref="ScriptAsync"/> y
/// <see cref="DependenciesAsync"/> aceptan un <see cref="DbObject"/> armado con ellos.
/// </remarks>
public interface IMetadataSource : IAsyncDisposable
{
    ConnectionProfile Profile { get; }

    /// <summary>Los datos del servidor de la última lectura; null si todavía no se leyeron.</summary>
    ServerInfo? Server { get; }

    void ForgetServerInfo();
    Task<ServerInfo> ServerInfoAsync(CancellationToken ct = default);
    Task<IReadOnlyDictionary<DbObjectKind, int>> CountAsync(CancellationToken ct = default);
    Task<DbObject?> FindObjectAsync(string name, CancellationToken ct = default);
    Task<IReadOnlyList<DbObject>> LoadObjectsAsync(DbObjectKind kind, CancellationToken ct = default);
    Task<IReadOnlyList<DbObject>> LoadAllObjectsAsync(CancellationToken ct = default);

    /// <summary>
    /// Los schemas de la base con la cantidad de objetos de cada tipo, para el árbol; null si el motor no tiene schemas
    /// (Firebird): el árbol va directo a los tipos, con <see cref="CountAsync"/>.
    /// </summary>
    Task<SchemaLayout?> SchemaLayoutAsync(CancellationToken ct = default) => Task.FromResult<SchemaLayout?>(null);

    /// <summary>Los objetos de un tipo en un schema (los del árbol, al abrir «Tablas» de un schema).</summary>
    async Task<IReadOnlyList<DbObject>> LoadSchemaObjectsAsync(string schema, DbObjectKind kind, CancellationToken ct = default) =>
        (await LoadObjectsAsync(kind, ct)).Where(o => o.Schema == schema).ToList();
    Task<TableUses> LoadTableUsesAsync(CancellationToken ct = default);
    Task<ViewEditInfo> ViewEditInfoAsync(string view, CancellationToken ct = default);
    Task<IReadOnlyList<DbColumn>> LoadColumnsAsync(string relation, CancellationToken ct = default);

    /// <summary>
    /// La firma (los tipos de los argumentos, con la forma de <see cref="DbObject.Signature"/>) de la función o el
    /// procedimiento que crea o reemplaza el DDL; null si el motor no tiene sobrecarga (Firebird), si no es el DDL de una
    /// rutina o si no se puede leer. Sirve para que compilar no cree ni reemplace otra versión de una rutina sobrecargada.
    /// </summary>
    Task<string?> RoutineSignatureAsync(string ddl, CancellationToken ct = default) => Task.FromResult<string?>(null);
    Task<ObjectScript> ScriptAsync(DbObject obj, CancellationToken ct = default);
    Task<IReadOnlyList<DbDependency>> DependenciesAsync(DbObject obj, CancellationToken ct = default);
    Task<IReadOnlyList<DbDependency>> ColumnUsageAsync(string table, string column, CancellationToken ct = default);

    /// <summary>Quién tiene abierta una transacción (para avisar quién bloquea); null si ya no está.</summary>
    Task<TransactionOwner?> TransactionOwnerAsync(long transactionId, CancellationToken ct = default);

    Task<SchemaGraph> LoadSchemaGraphAsync(int hubThreshold = SchemaGraph.DefaultHubThreshold, CancellationToken ct = default);
    Task<(string? Plan, bool Explained)> PlanAsync(string sql, CancellationToken ct = default);
    Task<DatabaseSchema> ReadSchemaAsync(SchemaScriptOptions options, IProgress<SchemaProgress>? progress = null, CancellationToken ct = default);
    Task<IReadOnlyList<MetadataSearchHit>> SearchAsync(string text, MetadataSearchOptions? options = null, CancellationToken ct = default);
}
