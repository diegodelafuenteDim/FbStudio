using DbStudio.Core.Data;
using DbStudio.Core.Engine;
using DbStudio.Core.Import;
using DbStudio.Core.Metadata;
using DbStudio.Core.Profiles;
using DbStudio.Core.Sql;
using DbStudio.Firebird.Metadata;
using DbStudio.Firebird.Sql;

namespace DbStudio.Firebird;

/// <summary>El motor Firebird: crea las sesiones con FirebirdClient y responde las lecturas sueltas.</summary>
public sealed class FirebirdEngine : IDatabaseEngine
{
    public const string EngineId = "firebird";

    public string Id => EngineId;

    public ISqlDialect Dialect => FirebirdDialect.Instance;

    /// <summary>Los tipos de objeto de Firebird, en el orden de siempre.</summary>
    public static IReadOnlyList<DbObjectKind> Kinds { get; } =
    [
        DbObjectKind.Table, DbObjectKind.View, DbObjectKind.Procedure, DbObjectKind.Function, DbObjectKind.Package, DbObjectKind.Trigger,
        DbObjectKind.Generator, DbObjectKind.Exception, DbObjectKind.Domain, DbObjectKind.Index, DbObjectKind.Role,
    ];

    public IReadOnlyList<DbObjectKind> ObjectKinds => Kinds;

    /// <summary>Firebird tiene todo: script de la base, comparar, importar, datos de prueba, conector MCP y monitoreo.</summary>
    public EngineFeatures Features => EngineFeatures.All;

    public ISchemaScripts Scripts => FirebirdSchemaScripts.Instance;

    public IQuerySession CreateQuerySession(ConnectionProfile profile, string password) => new QuerySession(profile, password);

    public IMetadataSource CreateMetadataSource(ConnectionProfile profile, string password) => new MetadataExplorer(profile, password);

    public ITableDataSession CreateTableDataSession(ConnectionProfile profile, string password) => new TableDataSession(profile, password);

    public Task<MetadataCatalog> LoadCatalogAsync(ConnectionProfile profile, string password, CancellationToken ct = default) =>
        MetadataReader.LoadCatalogAsync(profile, password, ct);

    public Task<long?> CountRowsAsync(ConnectionProfile profile, string password, string select, CancellationToken ct = default,
        IReadOnlyList<object?>? parameters = null) =>
        QuerySession.CountRowsAsync(profile, password, select, ct, parameters);

    public Task<TableRows> ReadTableAsync(ConnectionProfile profile, string password, string table, IReadOnlyList<string> columns,
        IReadOnlyList<string> key, int limit, CancellationToken ct = default) =>
        TableDataReader.ReadAsync(profile, password, table, columns, key, limit, ct);

    public Task<ImportResult> ImportAsync(ConnectionProfile profile, string password, string table, IReadOnlyList<string> columns,
        IEnumerable<(long Row, object?[] Values)> rows, ImportOptions options, IProgress<long>? progress = null, CancellationToken ct = default) =>
        DataImporter.ImportAsync(profile, password, table, columns, rows, options, progress, ct);

    public Task<long> MaxAsync(ConnectionProfile profile, string password, string table, string column, CancellationToken ct = default) =>
        TestDataQueries.MaxAsync(profile, password, table, column, ct);

    public Task<IReadOnlyList<object>> ValuesAsync(ConnectionProfile profile, string password, string table, string column, int limit = 1000,
        CancellationToken ct = default) =>
        TestDataQueries.ValuesAsync(profile, password, table, column, limit, ct);
}
