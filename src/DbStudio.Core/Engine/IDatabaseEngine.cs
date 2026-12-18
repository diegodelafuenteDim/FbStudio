using DbStudio.Core.Profiles;
using DbStudio.Core.Sql;
using DbStudio.Core.Data;
using DbStudio.Core.Import;

namespace DbStudio.Core.Engine;

/// <summary>
/// La puerta de entrada de un motor de base de datos: crea las sesiones y responde las lecturas sueltas que usan las
/// pantallas comunes. La app lo pide según el perfil.
/// </summary>
public interface IDatabaseEngine
{
    /// <summary>Identificador estable del motor ("firebird").</summary>
    string Id { get; }

    /// <summary>El SQL del motor: comillas, literales, límites y el resto de lo que cambia entre motores.</summary>
    ISqlDialect Dialect { get; }

    /// <summary>Los tipos de objeto que tiene el motor, en el orden en que se muestran (árbol, áreas, filtros).</summary>
    IReadOnlyList<Metadata.DbObjectKind> ObjectKinds { get; }

    /// <summary>
    /// Lo que tiene el motor además de lo de todos (script de la base, comparar, importar, datos de prueba, conector MCP,
    /// monitoreo): la interfaz no muestra lo que no tiene.
    /// </summary>
    EngineFeatures Features { get; }

    /// <summary>El script de la base, su documentación y el script para igualar dos bases.</summary>
    ISchemaScripts Scripts { get; }

    IQuerySession CreateQuerySession(ConnectionProfile profile, string password);
    IMetadataSource CreateMetadataSource(ConnectionProfile profile, string password);
    ITableDataSession CreateTableDataSession(ConnectionProfile profile, string password);

    /// <summary>El catálogo de nombres para el autocompletado.</summary>
    Task<MetadataCatalog> LoadCatalogAsync(ConnectionProfile profile, string password, CancellationToken ct = default);

    /// <summary>Cuenta las filas de un SELECT con una conexión aparte, de solo lectura; null si no se puede contar.</summary>
    Task<long?> CountRowsAsync(ConnectionProfile profile, string password, string select, CancellationToken ct = default,
        IReadOnlyList<object?>? parameters = null);

    /// <summary>Lee las filas de una tabla, ordenadas por <paramref name="key"/>, para comparar datos entre bases.</summary>
    Task<TableRows> ReadTableAsync(ConnectionProfile profile, string password, string table, IReadOnlyList<string> columns,
        IReadOnlyList<string> key, int limit, CancellationToken ct = default);

    /// <param name="rows">Los valores de cada fila en el orden de <paramref name="columns"/>, con el renglón del archivo.</param>
    Task<ImportResult> ImportAsync(ConnectionProfile profile, string password, string table, IReadOnlyList<string> columns,
        IEnumerable<(long Row, object?[] Values)> rows, ImportOptions options, IProgress<long>? progress = null, CancellationToken ct = default);

    /// <summary>El máximo de una columna (para seguir la numeración en los datos de prueba).</summary>
    Task<long> MaxAsync(ConnectionProfile profile, string password, string table, string column, CancellationToken ct = default);

    /// <summary>Valores que ya existen en una columna (para las claves foráneas de los datos de prueba).</summary>
    Task<IReadOnlyList<object>> ValuesAsync(ConnectionProfile profile, string password, string table, string column, int limit = 1000,
        CancellationToken ct = default);
}
