using DbStudio.Core.Diagrams;
using DbStudio.Core.Engine;
using DbStudio.Core.Metadata;
using DbStudio.Core.Profiles;
using DbStudio.Ui;
using DbStudio.Ui.ViewModels;

namespace FbStudio.App.Tests;

/// <summary>
/// El árbol de bases con un motor que tiene schemas (PgWorks), sin base ni interfaz: base → schema → tipo → objeto, con
/// las extensiones al final; el filtro, los conteos, las columnas y el SQL con el schema adelante. Y que con un motor
/// sin schemas (Firebird) el árbol quede como siempre.
/// </summary>
[Trait("Category", "NoDatabase")]
public sealed class SchemaTreeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fbstudio-schematree-" + Guid.NewGuid().ToString("N"));

    private static readonly ConnectionProfile Sueldos = new()
    {
        Name = "Sueldos", Host = "localhost", Port = 5432, Database = "sueldos", User = "pgworks", Environment = ProfileEnvironment.Desarrollo,
    };

    private static DbObject In(string schema, DbObjectKind kind, string name, string? signature = null) =>
        new(kind, name) { Schema = schema, Signature = signature };

    private static readonly IReadOnlyList<DbObject> Objects =
    [
        In("public", DbObjectKind.Table, "areas"),
        In("public", DbObjectKind.Table, "empleados"),
        In("public", DbObjectKind.View, "v_empleados"),
        In("public", DbObjectKind.Function, "f_suma", "integer, integer"),
        In("public", DbObjectKind.Function, "f_suma", "numeric, numeric"),
        In("auditoria", DbObjectKind.Table, "cambios"),
        In("auditoria", DbObjectKind.Table, "empleados"),
        new(DbObjectKind.Extension, "pgcrypto", "1.3 · public"),
    ];

    private DatabaseTreeViewModel Open(bool schemas = true)
    {
        var store = AppServices.CreateProfileStore(_folder);
        store.Upsert(Sueldos, "clave");
        return new DatabaseTreeViewModel(store) { CreateSource = (p, _) => new FakeSource(p, schemas) };
    }

    private static TreeNode Row(DatabaseTreeViewModel tree, TreeNodeKind kind, string text, string? schema = null) =>
        tree.Rows.Single(n => n.Kind == kind && n.Text == text && (schema is null || (n.Schema ?? n.Object?.Schema) == schema));

    [Fact]
    public async Task Va_por_schema_con_las_extensiones_al_final_y_el_primero_abierto()
    {
        var tree = Open();
        var db = tree.Rows.Single(n => n.Kind == TreeNodeKind.Database);
        await tree.ConnectAsync(db);

        string Line(TreeNode n) => n == db ? n.Text : new string(' ', 2 * (n.Level - db.Level - 1)) + $"{n.Text} {n.Detail}";
        Assert.Equal(["Sueldos", "public 5", "  Tablas 2", "  Vistas 1", "  Funciones 2", "auditoria 2", "Extensiones 1"],
            tree.Rows.SkipWhile(n => n != db).Select(Line));
        Assert.StartsWith("conectada · PostgreSQL 16.4", db.Detail);

        await tree.ToggleAsync(Row(tree, TreeNodeKind.Schema, "auditoria"));
        await tree.ToggleAsync(Row(tree, TreeNodeKind.Category, "Tablas", "auditoria"));
        Assert.Equal(["cambios", "empleados"], tree.Rows.Where(n => n.Kind == TreeNodeKind.Object && n.Object!.Schema == "auditoria").Select(n => n.Text));
        await tree.ToggleAsync(Row(tree, TreeNodeKind.Category, "Funciones", "public"));
        // La sobrecarga se distingue por los tipos.
        Assert.Equal(["f_suma(integer, integer)", "f_suma(numeric, numeric)"],
            tree.Rows.Where(n => n is { Kind: TreeNodeKind.Object, Object.Kind: DbObjectKind.Function }).Select(n => n.Text));
    }

    [Fact]
    public async Task Las_columnas_y_el_SQL_del_objeto_van_con_su_schema()
    {
        var tree = Open();
        await tree.ConnectAsync(tree.Rows.Single(n => n.Kind == TreeNodeKind.Database));
        await tree.ToggleAsync(Row(tree, TreeNodeKind.Schema, "auditoria"));
        await tree.ToggleAsync(Row(tree, TreeNodeKind.Category, "Tablas", "auditoria"));
        var empleados = Row(tree, TreeNodeKind.Object, "empleados", "auditoria");
        await tree.ToggleAsync(empleados);
        // Las columnas de la de auditoria, no las de public: se piden con el nombre con schema.
        Assert.Equal(["id", "nota"], empleados.Children!.Select(c => c.Text));

        var dialect = AppServices.DialectFor(Sueldos);
        var expected = $"{dialect.Quote("auditoria")}.{dialect.Quote("empleados")}";
        Assert.Equal(expected, DatabaseTreeViewModel.EditorText(empleados));
        Assert.Equal(expected, DatabaseTreeViewModel.ObjectKey(empleados, empleados.Object!));
        string? sql = null;
        tree.QueryRequested += (_, _, text) => sql = text;
        tree.RequestSelectFirst100(empleados);
        Assert.Contains($"FROM {expected}", sql);
        DbObject? opened = null;
        tree.ObjectRequested += (_, o) => opened = o;
        await tree.ActivateAsync(empleados);
        Assert.Equal(("auditoria", "empleados"), (opened!.Schema, opened.Name));
    }

    [Fact]
    public async Task El_filtro_busca_en_todos_los_schemas_y_dice_cuantos_hay_en_cada_uno()
    {
        var tree = Open();
        await tree.ConnectAsync(tree.Rows.Single(n => n.Kind == TreeNodeKind.Database));
        tree.Filter = "empleados";

        // Se cargan solas las categorías que hacen falta, también las del schema cerrado.
        var found = tree.Rows.Where(n => n.Kind == TreeNodeKind.Object).Select(n => $"{n.Object!.Schema}.{n.Text}").ToList();
        Assert.Equal(["public.empleados", "public.v_empleados", "auditoria.empleados"], found);
        var auditoria = Row(tree, TreeNodeKind.Schema, "auditoria");
        Assert.Equal(("1 de 2", false), (auditoria.Detail, auditoria.IsDimmed));
        Assert.True(auditoria.FilterOpen);                                                        // estaba cerrado: se abre solo
        Assert.Equal("1 de 2", Row(tree, TreeNodeKind.Category, "Tablas", "public").Detail);
        Assert.True(Row(tree, TreeNodeKind.Category, "Funciones", "public").IsDimmed);
        Assert.Equal("0 de 1", Row(tree, TreeNodeKind.Category, "Extensiones").Detail);

        tree.Filter = "cambios";
        Assert.Equal(["auditoria.cambios"], tree.Rows.Where(n => n.Kind == TreeNodeKind.Object).Select(n => $"{n.Object!.Schema}.{n.Text}"));
        var publicSchema = Row(tree, TreeNodeKind.Schema, "public");
        Assert.True(publicSchema.IsDimmed);
        Assert.DoesNotContain(tree.Rows, n => n.Kind == TreeNodeKind.Category && n.Schema == "public");  // sin coincidencias: cerrado

        tree.Filter = "";
        Assert.Equal("5", publicSchema.Detail);
        Assert.False(publicSchema.IsDimmed);
        Assert.False(Row(tree, TreeNodeKind.Schema, "auditoria").FilterOpen);
    }

    [Fact]
    public async Task Sin_schemas_el_arbol_queda_como_siempre()
    {
        var tree = Open(schemas: false);
        var db = tree.Rows.Single(n => n.Kind == TreeNodeKind.Database);
        await tree.ConnectAsync(db);
        // Tablas, Vistas y Procedimientos siempre; el resto, si hay.
        Assert.Equal(["Tablas 4", "Vistas 1", "Procedimientos 0", "Funciones 2", "Extensiones 1"],
            tree.Rows.Where(n => n.Parent == db).Select(n => $"{n.Text} {n.Detail}"));
        Assert.DoesNotContain(tree.Rows, n => n.Kind == TreeNodeKind.Schema);
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>Una base con dos schemas (o, sin schemas, los mismos objetos sueltos) que solo responde lo que usa el árbol.</summary>
    private sealed class FakeSource(ConnectionProfile profile, bool schemas) : IMetadataSource
    {
        public ConnectionProfile Profile { get; } = profile;
        public ServerInfo? Server { get; private set; }
        public void ForgetServerInfo() => Server = null;

        public Task<ServerInfo> ServerInfoAsync(CancellationToken ct = default) =>
            Task.FromResult(Server ??= new ServerInfo("16.4", 0, 0, 0, 8192, "UTF8") { Product = "PostgreSQL", TestedMajors = [16] });

        public Task<IReadOnlyDictionary<DbObjectKind, int>> CountAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<DbObjectKind, int>>(Objects.GroupBy(o => o.Kind).ToDictionary(g => g.Key, g => g.Count()));

        public Task<SchemaLayout?> SchemaLayoutAsync(CancellationToken ct = default) => Task.FromResult(schemas
            ? new SchemaLayout(
                Objects.Where(o => o.Schema is not null).GroupBy(o => o.Schema!)
                    .Select(g => new SchemaObjects(g.Key, g.GroupBy(o => o.Kind).Select(k => new KindCount(k.Key, k.Count())).ToList())).ToList(),
                [new KindCount(DbObjectKind.Extension, 1)])
            : null);

        public Task<IReadOnlyList<DbObject>> LoadObjectsAsync(DbObjectKind kind, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DbObject>>(Objects.Where(o => o.Kind == kind).ToList());

        public Task<IReadOnlyList<DbObject>> LoadSchemaObjectsAsync(string schema, DbObjectKind kind, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DbObject>>(Objects.Where(o => o.Kind == kind && o.Schema == schema).ToList());

        public Task<IReadOnlyList<DbObject>> LoadAllObjectsAsync(CancellationToken ct = default) => Task.FromResult(Objects);

        public Task<IReadOnlyList<DbColumn>> LoadColumnsAsync(string relation, CancellationToken ct = default)
        {
            var dialect = AppServices.DialectFor(Profile);
            var table = Objects.Single(o => DbObjectKinds.IsRelation(o.Kind) && o.Key(dialect) == relation);
            IReadOnlyList<DbColumn> columns = table.Schema == "auditoria"
                ? [new DbColumn("id", "integer", true, true, null, null), new DbColumn("nota", "text", false, false, null, null)]
                : [new DbColumn("id", "integer", true, true, null, null), new DbColumn("nombre", "varchar(80)", true, false, null, null)];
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
