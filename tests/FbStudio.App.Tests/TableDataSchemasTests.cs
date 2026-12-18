using DbStudio.Core.Data;
using DbStudio.Core.Diagrams;
using DbStudio.Core.Engine;
using DbStudio.Core.Metadata;
using DbStudio.Core.Profiles;
using DbStudio.Core.Results;
using DbStudio.Core.Sql;
using DbStudio.Ui;
using DbStudio.Ui.Resources;
using DbStudio.Ui.ViewModels;

namespace FbStudio.App.Tests;

/// <summary>
/// La pestaña Datos y la compilación con un motor que tiene schemas (PgWorks), sin base ni interfaz: dos tablas que se
/// llaman igual en schemas distintos se abren cada una con sus columnas y sus filas, y los cambios van a la de su
/// schema. Y al compilar desde la pestaña del objeto, el DDL tiene que ser de ese schema.
/// </summary>
[Trait("Category", "NoDatabase")]
public sealed class TableDataSchemasTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fbstudio-dataschemas-" + Guid.NewGuid().ToString("N"));

    private static readonly ConnectionProfile Sueldos = new()
    {
        Name = "Sueldos", Host = "localhost", Port = 5432, Database = "sueldos", User = "pgworks", Environment = ProfileEnvironment.Desarrollo,
    };

    private static DbObject In(string schema, string name, DbObjectKind kind = DbObjectKind.Table) => new(kind, name) { Schema = schema };

    private static readonly IReadOnlyList<DbObject> Objects = [In("public", "empleados"), In("auditoria", "empleados")];

    [Fact]
    public async Task Dos_tablas_con_el_mismo_nombre_en_schemas_distintos_se_abren_cada_una_con_sus_datos()
    {
        var store = AppServices.CreateProfileStore(_folder);
        store.Upsert(Sueldos, "clave");
        var vm = new MainWindowViewModel(store)
        {
            PreviewScriptAsync = p => Task.FromResult(new ScriptPreviewResult(ScriptPreviewChoice.Run, p.WithCommit)),
        };
        vm.Tree.CreateSource = (p, _) => new FakeSource(p);
        var profile = vm.Profiles.Single();
        await vm.Tree.ToggleAsync(vm.Tree.Rows.Single(n => n.Kind == TreeNodeKind.Database)); // conectada (a la base falsa)
        var session = new FakeSession(profile);

        TableDataViewModel Open(DbObject obj)
        {
            var tab = new EditorTabViewModel(vm, profile, obj.DisplayName) { Kind = EditorTabKind.Object, Object = obj };
            var data = tab.Data!;
            data.CreateSession = (_, _) => session;
            return data;
        }
        var publico = Open(In("public", "empleados"));
        var auditoria = Open(In("auditoria", "empleados"));
        await publico.ReloadAsync();
        await auditoria.ReloadAsync();

        var dialect = AppServices.DialectFor(profile);
        Assert.Equal([In("public", "empleados").SqlName(dialect), In("auditoria", "empleados").SqlName(dialect)], session.Read);
        Assert.Equal(("public.empleados", "auditoria.empleados"), (publico.Table, auditoria.Table));
        Assert.Equal(["id", "nombre"], publico.Columns.Select(c => c.Name));
        Assert.Equal(["id", "nota"], auditoria.Columns.Select(c => c.Name));
        Assert.Equal(["Ana", "Beto", "Carla"], publico.Rows.Select(r => r[1]));
        Assert.Equal(["alta de Ana", "baja de Beto"], auditoria.Rows.Select(r => r[1]));
        Assert.True(auditoria.CanEditTable);

        // Lo que se cambia va a la tabla de su schema.
        Assert.Null(auditoria.SetValue(auditoria.Rows[1], 1, "baja de Beto, corregida"));
        await auditoria.ApplyAsync();
        var update = Assert.Single(session.Applied);
        Assert.StartsWith($"UPDATE {In("auditoria", "empleados").SqlName(dialect)} SET ", update.Command.Sql);
        Assert.Equal("baja de Beto, corregida", auditoria.Rows[1][1]);
        Assert.Equal(["Ana", "Beto", "Carla"], publico.Rows.Select(r => r[1]));
        Assert.Equal(In("auditoria", "empleados").SqlName(dialect), auditoria.SqlTable);
    }

    [Fact]
    public void Al_compilar_el_DDL_tiene_que_ser_del_objeto_y_con_schemas_tambien_de_su_schema()
    {
        // Sin schemas (Firebird): por el nombre, como siempre.
        var firebird = new DbObject(DbObjectKind.Procedure, "P_CONTAR");
        Assert.Null(EditorTabViewModel.CompileMismatch(new DdlTargetName("PROCEDURE", null, "P_CONTAR"), firebird));
        Assert.Equal(string.Format(Strings.CompileOtherObject, "P_OTRO", "P_CONTAR"),
            EditorTabViewModel.CompileMismatch(new DdlTargetName("PROCEDURE", null, "P_OTRO"), firebird));

        // Con schemas: el mismo nombre en otro schema es otro objeto, y sin schema escrito no se sabe dónde queda.
        var function = In("auditoria", "f_registrar", DbObjectKind.Function) with { Signature = "integer" };
        Assert.Null(EditorTabViewModel.CompileMismatch(new DdlTargetName("FUNCTION", "auditoria", "f_registrar"), function));
        Assert.Equal(string.Format(Strings.CompileOtherObject, "public.f_registrar", "auditoria.f_registrar(integer)"),
            EditorTabViewModel.CompileMismatch(new DdlTargetName("FUNCTION", "public", "f_registrar"), function));
        Assert.Equal(string.Format(Strings.CompileNoSchema, "auditoria.f_registrar"),
            EditorTabViewModel.CompileMismatch(new DdlTargetName("FUNCTION", null, "f_registrar"), function));
        Assert.Equal(string.Format(Strings.CompileOtherObject, "f_otra", "auditoria.f_registrar(integer)"),
            EditorTabViewModel.CompileMismatch(new DdlTargetName("FUNCTION", null, "f_otra"), function));

        // Un trigger va por su tabla, con su schema.
        var trigger = new DbObject(DbObjectKind.Trigger, "trg_cambios", Owner: "empleados") { Schema = "auditoria" };
        Assert.Null(EditorTabViewModel.CompileMismatch(new DdlTargetName("TRIGGER", null, "trg_cambios", "auditoria", "empleados"), trigger));
        Assert.Equal(string.Format(Strings.CompileOtherObject, "trg_cambios ON public.empleados", "trg_cambios ON auditoria.empleados"),
            EditorTabViewModel.CompileMismatch(new DdlTargetName("TRIGGER", null, "trg_cambios", "public", "empleados"), trigger));
        Assert.Equal(string.Format(Strings.CompileNoSchema, "trg_cambios ON auditoria.empleados"),
            EditorTabViewModel.CompileMismatch(new DdlTargetName("TRIGGER", null, "trg_cambios", null, "empleados"), trigger));
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>La conexión de la pestaña, falsa: cada schema con sus filas; guarda qué tablas leyó y qué se aplicó.</summary>
    private sealed class FakeSession(ConnectionProfile profile) : ITableDataSession
    {
        public ConnectionProfile Profile { get; } = profile;
        public TimeSpan LockTimeout { get; set; }
        public List<string> Read { get; } = [];
        public List<ChangeStatement> Applied { get; } = [];

        public Task<TablePage> ReadPageAsync(TableQuery query, int offset, int count, IReadOnlyList<object?>? after = null, CancellationToken ct = default)
        {
            Read.Add(query.SqlTable);
            var columns = query.Columns.Select((c, i) => new ColumnInfo(i, c.Name, c.Type)).ToArray();
            List<object[]> rows = query.Schema == "auditoria"
                ? [[1, "alta de Ana"], [2, "baja de Beto"]]
                : [[1, "Ana"], [2, "Beto"], [3, "Carla"]];
            return Task.FromResult(new TablePage(columns, rows, false));
        }

        public Task<List<ValueCount>> DistinctAsync(TableQuery query, int column, int limit, CancellationToken ct = default) => Task.FromResult(new List<ValueCount>());
        public Task<long> CountAsync(TableQuery query, CancellationToken ct = default) => Task.FromResult(0L);

        public Task<ApplyResult> ApplyAsync(IReadOnlyList<ChangeStatement> statements, CancellationToken ct = default)
        {
            Applied.AddRange(statements);
            return Task.FromResult(new ApplyResult(true, statements.Count));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>Una base con dos schemas que tienen una tabla con el mismo nombre; solo responde lo que usan el árbol y la pestaña.</summary>
    private sealed class FakeSource(ConnectionProfile profile) : IMetadataSource
    {
        public ConnectionProfile Profile { get; } = profile;
        public ServerInfo? Server { get; private set; }
        public void ForgetServerInfo() => Server = null;

        public Task<ServerInfo> ServerInfoAsync(CancellationToken ct = default) =>
            Task.FromResult(Server ??= new ServerInfo("16.4", 0, 0, 0, 8192, "UTF8") { Product = "PostgreSQL", TestedMajors = [16] });

        public Task<IReadOnlyDictionary<DbObjectKind, int>> CountAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<DbObjectKind, int>>(new Dictionary<DbObjectKind, int> { [DbObjectKind.Table] = 2 });

        public Task<SchemaLayout?> SchemaLayoutAsync(CancellationToken ct = default) => Task.FromResult<SchemaLayout?>(new SchemaLayout(
            [new SchemaObjects("public", [new KindCount(DbObjectKind.Table, 1)]), new SchemaObjects("auditoria", [new KindCount(DbObjectKind.Table, 1)])], []));

        public Task<IReadOnlyList<DbObject>> LoadObjectsAsync(DbObjectKind kind, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DbObject>>(Objects.Where(o => o.Kind == kind).ToList());

        public Task<IReadOnlyList<DbObject>> LoadSchemaObjectsAsync(string schema, DbObjectKind kind, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DbObject>>(Objects.Where(o => o.Kind == kind && o.Schema == schema).ToList());

        public Task<IReadOnlyList<DbObject>> LoadAllObjectsAsync(CancellationToken ct = default) => Task.FromResult(Objects);

        /// <summary>Las columnas por el nombre con schema: con el nombre solo no se sabría de cuál de las dos es.</summary>
        public Task<IReadOnlyList<DbColumn>> LoadColumnsAsync(string relation, CancellationToken ct = default)
        {
            var dialect = AppServices.DialectFor(Profile);
            var table = Objects.Single(o => o.Key(dialect) == relation);
            IReadOnlyList<DbColumn> columns = table.Schema == "auditoria"
                ? [new DbColumn("id", "INTEGER", true, true, null, null), new DbColumn("nota", "VARCHAR(200)", false, false, null, null)]
                : [new DbColumn("id", "INTEGER", true, true, null, null), new DbColumn("nombre", "VARCHAR(80)", true, false, null, null)];
            return Task.FromResult(columns);
        }

        public Task<DbObject?> FindObjectAsync(string name, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<TableUses> LoadTableUsesAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<ViewEditInfo> ViewEditInfoAsync(string view, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<ObjectScript> ScriptAsync(DbObject obj, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<DbDependency>> DependenciesAsync(DbObject obj, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<DbDependency>> ColumnUsageAsync(string table, string column, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<TransactionOwner?> TransactionOwnerAsync(long transactionId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<SchemaGraph> LoadSchemaGraphAsync(int hubThreshold = SchemaGraph.DefaultHubThreshold, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<(string? Plan, bool Explained)> PlanAsync(string sql, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<DatabaseSchema> ReadSchemaAsync(SchemaScriptOptions options, IProgress<SchemaProgress>? progress = null, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<IReadOnlyList<MetadataSearchHit>> SearchAsync(string text, MetadataSearchOptions? options = null, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
