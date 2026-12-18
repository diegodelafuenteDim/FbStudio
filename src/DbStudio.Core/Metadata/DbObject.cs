namespace DbStudio.Core.Metadata;

public enum DbObjectKind
{
    Table,
    View,
    Procedure,
    Function,
    Package,
    Trigger,
    Generator,
    Exception,
    Domain,
    Index,
    Role,

    // Los que siguen no existen en Firebird (van al final: el orden de los anteriores no cambia).

    /// <summary>Secuencia de PostgreSQL (en Firebird son los generadores).</summary>
    Sequence,
    MaterializedView,

    /// <summary>Tipo propio: enumerado, compuesto o rango.</summary>
    Type,

    /// <summary>Extensión instalada en la base (a nivel de base, no de schema).</summary>
    Extension,
    Schema,
}

/// <param name="Detail">Dato secundario para mostrar al lado (tabla de un trigger o índice, tipo de un dominio, etc.).</param>
/// <param name="Inactive">Trigger o índice desactivado.</param>
/// <param name="Owner">Tabla o vista de un trigger o índice (para las áreas, F-9); null en los demás.</param>
public sealed record DbObject(DbObjectKind Kind, string Name, string? Detail = null, bool Inactive = false, string? Owner = null)
{
    /// <summary>El schema del objeto en los motores que tienen (PostgreSQL); null en Firebird.</summary>
    public string? Schema { get; init; }

    /// <summary>
    /// Los tipos de los argumentos de una función o un procedimiento («integer, text»), que lo distinguen de otro con el
    /// mismo nombre (sobrecarga); null en Firebird y en los demás objetos.
    /// </summary>
    public string? Signature { get; init; }

    /// <summary>Para mostrar: «auditoria.cambios», «public.f_suma(integer, integer)»; en Firebird, el nombre.</summary>
    public string DisplayName => (Schema is null ? Name : $"{Schema}.{Name}") + (Signature is null ? "" : $"({Signature})");

    /// <summary>El nombre para escribirlo en SQL: con el schema adelante si tiene, cada parte con las comillas del motor.</summary>
    public string SqlName(Sql.ISqlDialect dialect) => Schema is null ? dialect.Quote(Name) : $"{dialect.Quote(Schema)}.{dialect.Quote(Name)}";

    /// <summary>
    /// Lo que reciben las lecturas por nombre de <see cref="Engine.IMetadataSource"/> (columnas, dónde se usa, buscar) y
    /// lo que identifica al objeto en las dependencias, la búsqueda y los diagramas: en Firebird, el nombre tal cual; con
    /// schema, <see cref="SqlName"/>; una rutina, con sus tipos entre paréntesis, y un trigger, con su tabla en el medio
    /// («public.empleados.trg_cambios»: el nombre de un trigger se repite entre tablas).
    /// </summary>
    public string Key(Sql.ISqlDialect dialect) =>
        Schema is null ? Name
        : Kind == DbObjectKind.Trigger && Owner is not null ? $"{dialect.Quote(Schema)}.{dialect.Quote(Owner)}.{dialect.Quote(Name)}"
        : SqlName(dialect) + (Signature is null ? "" : $"({Signature})");
}

/// <param name="Description">Comentario de la columna (algunas bases guardan ahí metadata, p. ej. #FK_%TABLA,%CODIGO,%NOMBRE#).</param>
/// <param name="IsComputed">Columna calculada (COMPUTED BY): se muestra pero no se edita.</param>
public sealed record DbColumn(string Name, string Type, bool NotNull, bool IsPrimaryKey, string? Domain, string? Description, bool IsComputed = false)
{
    public string Flags => (IsPrimaryKey ? "PK " : "") + (NotNull ? "NOT NULL" : "");

    /// <summary>El valor por defecto como lo guarda el motor («now()», «'activo'::estado»); null si no tiene o el motor no lo informa.</summary>
    public string? Default { get; init; }

    /// <summary>Columna de identidad: «ALWAYS» o «BY DEFAULT»; null si no es una o el motor no lo informa (Firebird).</summary>
    public string? Identity { get; init; }

    /// <summary>
    /// En la pestaña Datos, un tipo que la grilla no sabe escribir ni comparar (<see cref="Sql.ISqlDialect.DataTabType"/>
    /// null: arrays, json, intervalos… en PostgreSQL): se lee, se filtra y se agrupa como texto, y no se edita. Nunca en
    /// Firebird.
    /// </summary>
    public bool TextOnly { get; init; }
}

public static class DbObjectKinds
{
    public static IReadOnlyList<DbObjectKind> All { get; } = Enum.GetValues<DbObjectKind>();

    public static string Label(DbObjectKind kind) => kind switch
    {
        DbObjectKind.Table => Resources.CoreStrings.KindTablePlural,
        DbObjectKind.View => Resources.CoreStrings.KindViewPlural,
        DbObjectKind.Procedure => Resources.CoreStrings.KindProcedurePlural,
        DbObjectKind.Function => Resources.CoreStrings.KindFunctionPlural,
        DbObjectKind.Package => Resources.CoreStrings.KindPackagePlural,
        DbObjectKind.Trigger => Resources.CoreStrings.KindTriggerPlural,
        DbObjectKind.Generator => Resources.CoreStrings.KindGeneratorPlural,
        DbObjectKind.Exception => Resources.CoreStrings.KindExceptionPlural,
        DbObjectKind.Domain => Resources.CoreStrings.KindDomainPlural,
        DbObjectKind.Index => Resources.CoreStrings.KindIndexPlural,
        DbObjectKind.Role => Resources.CoreStrings.KindRolePlural,
        DbObjectKind.Sequence => Resources.CoreStrings.KindSequencePlural,
        DbObjectKind.MaterializedView => Resources.CoreStrings.KindMaterializedViewPlural,
        DbObjectKind.Type => Resources.CoreStrings.KindTypePlural,
        DbObjectKind.Extension => Resources.CoreStrings.KindExtensionPlural,
        DbObjectKind.Schema => Resources.CoreStrings.KindSchemaPlural,
        _ => kind.ToString(),
    };

    /// <summary>Nombre en singular, para títulos ("Procedimiento P_CONTAR").</summary>
    public static string Singular(DbObjectKind kind) => kind switch
    {
        DbObjectKind.Table => Resources.CoreStrings.KindTable,
        DbObjectKind.View => Resources.CoreStrings.KindView,
        DbObjectKind.Procedure => Resources.CoreStrings.KindProcedure,
        DbObjectKind.Function => Resources.CoreStrings.KindFunction,
        DbObjectKind.Package => Resources.CoreStrings.KindPackage,
        DbObjectKind.Trigger => Resources.CoreStrings.KindTrigger,
        DbObjectKind.Generator => Resources.CoreStrings.KindGenerator,
        DbObjectKind.Exception => Resources.CoreStrings.KindException,
        DbObjectKind.Domain => Resources.CoreStrings.KindDomain,
        DbObjectKind.Index => Resources.CoreStrings.KindIndex,
        DbObjectKind.Role => Resources.CoreStrings.KindRole,
        DbObjectKind.Sequence => Resources.CoreStrings.KindSequence,
        DbObjectKind.MaterializedView => Resources.CoreStrings.KindMaterializedView,
        DbObjectKind.Type => Resources.CoreStrings.KindType,
        DbObjectKind.Extension => Resources.CoreStrings.KindExtension,
        DbObjectKind.Schema => Resources.CoreStrings.KindSchema,
        _ => kind.ToString(),
    };

    /// <summary>Se editan y compilan desde su pestaña con CREATE OR ALTER.</summary>
    public static bool IsCompilable(DbObjectKind kind) =>
        kind is DbObjectKind.Procedure or DbObjectKind.Trigger or DbObjectKind.View or DbObjectKind.Function;

    /// <summary>Tablas y vistas (también las materializadas) tienen columnas para mostrar y se pueden consultar con SELECT.</summary>
    public static bool IsRelation(DbObjectKind kind) => kind is DbObjectKind.Table or DbObjectKind.View or DbObjectKind.MaterializedView;
}
