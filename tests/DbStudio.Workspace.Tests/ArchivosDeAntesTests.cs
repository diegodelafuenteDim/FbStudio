using DbStudio.Core.Diagrams;
using DbStudio.Core.Metadata;
using DbStudio.Core.Profiles;
using DbStudio.Core.Sql;

namespace DbStudio.Workspace.Tests;

/// <summary>
/// Los archivos del usuario que escribió FbStudio 0.5.1, antes de que la base común pasara a llamarse DbStudio, se leen
/// igual y, al guardarlos de nuevo, quedan iguales: ninguno guarda nombres de tipos ni de namespaces, y las constantes
/// de cifrado y de formato («FbStudio.History», «FbStudio.ProfilesBackup», «FbStudio.Profiles») no cambiaron. Los
/// archivos de ArchivosDeAntes los escribió esa versión, tal cual (el historial y la sesión, con la clave de Linux y
/// macOS; lo cifrado con DPAPI solo lo abre el usuario de Windows que lo escribió, y no puede ir en una prueba).
/// </summary>
public sealed class ArchivosDeAntesTests : IDisposable
{
    private const string Frase = "una frase bastante larga";
    private static readonly string Antes = Path.Combine(AppContext.BaseDirectory, "ArchivosDeAntes");
    private static readonly Guid Ventas = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid Pruebas = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    private readonly string _nueva = Path.Combine(Path.GetTempPath(), "dbstudio-antes-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_nueva)) Directory.Delete(_nueva, recursive: true);
    }

    /// <summary>Lo que se guardó de nuevo es lo mismo que había (el fin de línea depende del sistema).</summary>
    private void Igual(string archivo) =>
        Assert.Equal(File.ReadAllText(Path.Combine(Antes, archivo)).ReplaceLineEndings(),
            File.ReadAllText(Path.Combine(_nueva, archivo)).ReplaceLineEndings());

    [Fact]
    public void Los_registros_se_leen_y_se_guardan_igual()
    {
        var perfiles = new ProfileStore(Antes, new MemorySecretStore()).Load();

        Assert.Equal(["Pruebas", "Ventas"], perfiles.Select(p => p.Name));
        var v = perfiles.Single(p => p.Id == Ventas);
        Assert.Equal(("localhost", 3051, "/datos/ventas.fdb", "SYSDBA", "LECTOR", "UTF8"), (v.Host, v.Port, v.Database, v.User, v.Role, v.Charset));
        Assert.Equal((ProfileEnvironment.Produccion, true, WireCryptMode.Required, false, true, "Clientes/Norte"),
            (v.Environment, v.ReadOnly, v.WireCrypt, v.SaveHistory, v.AssistantAccess, v.Folder));
        var p = perfiles.Single(x => x.Id == Pruebas);
        Assert.Equal((3050, "ISO8859_1", ProfileEnvironment.Desarrollo, WireCryptMode.Enabled), (p.Port, p.Charset, p.Environment, p.WireCrypt));

        new ProfileStore(_nueva, new MemorySecretStore()).Save(perfiles);
        Igual("profiles.json");
    }

    [Fact]
    public void Las_opciones_se_leen_y_se_guardan_igual()
    {
        var store = new SettingsStore(Antes);
        var o = store.Current;

        Assert.Null(store.LoadError);
        Assert.Equal((30, 100_000, AppTheme.Dark, "en", "0.5.1", 15.0), (o.HistoryRetentionDays, o.DefaultRowLimit, o.Theme, o.Language, o.LastSeenVersion, o.EditorFontSize));
        Assert.Equal("#8E2424", o.EnvironmentColors![ProfileEnvironment.Produccion]);
        Assert.Equal("#00796B", o.FolderColors!["Clientes"]);
        Assert.Equal(["C:/sql/uno.sql", "C:/sql/dos.sql"], o.RecentFiles!);
        Assert.Equal([new SqlTemplate("sel", "Select", "SELECT * FROM ${cursor}")], o.Templates!);
        Assert.Equal("C:/pg/bin/pg_dump.exe", o.EngineOption("pg_dump"));

        new SettingsStore(_nueva).Save(o);
        Igual("settings.json");
    }

    [Fact]
    public void Las_areas_el_diagrama_y_los_anchos_de_columnas_se_leen_y_se_guardan_igual()
    {
        var archivo = Path.Combine("areas", $"{Ventas:N}.json");
        var areas = new AreaStore(Antes).LoadFile(Path.Combine(Antes, archivo));
        Assert.Null(areas.Error);
        var area = Assert.Single(areas.File.Areas);
        Assert.Equal(("Turnos", "Agenda", true), (area.Name, area.Description, area.IncludeDependents));
        Assert.Equal(["TURNO*", "AGENDA"], area.Rules);
        Assert.Equal(["TURNO_LOG"], area.Exclude);
        var nuevas = new AreaStore(_nueva);
        Assert.False(nuevas.Save(nuevas.DefaultPath(Ventas), Ventas, areas.File, null).Conflict);
        Igual(archivo);

        var diagrama = DiagramFiles.Read(Path.Combine(Antes, "turnos.fbsdiagram"));
        Assert.Equal(("Ventas", "TURNOS", 2, false, 1), (diagrama.Database, diagrama.Source, diagrama.Hops, diagrama.HideHubs, diagrama.Layout));
        Assert.Equal(["MEDICOS"], diagrama.Added);
        Assert.Equal(new DiagramPosition(10, 20.5), diagrama.Positions["TURNOS"]);
        Assert.Equal("Turnos", diagrama.Area!.Name);
        Directory.CreateDirectory(_nueva);
        DiagramFiles.Write(Path.Combine(_nueva, "turnos.fbsdiagram"), diagrama);
        Igual("turnos.fbsdiagram");

        var columnas = new GridLayoutStore(Antes).Get(Ventas, "CLIENTES")!;
        Assert.Equal(["ID", "NOMBRE"], columnas.Order);
        Assert.Equal(180.5, columnas.Widths["NOMBRE"]);
        Assert.Equal(["CLAVE"], columnas.Hidden!);
    }

    [Fact]
    public void Las_consultas_propias_del_monitoreo_se_leen_y_se_guardan_igual()
    {
        var consulta = Assert.Single(new MonitorQueryStore(Antes, Neutral).Load());
        Assert.Equal((Pruebas, "Largas", "SELECT * FROM MON$STATEMENTS", "MON$ATTACHMENT_ID"), (consulta.Id, consulta.Name, consulta.Sql, consulta.AttachmentColumn));

        new MonitorQueryStore(_nueva, Neutral).Upsert(consulta);
        Igual("monitor-queries.json");
    }

    [Fact]
    public void Los_backups_de_registros_de_FbStudio_se_siguen_importando()
    {
        var plano = ProfileBackup.Read(Path.Combine(Antes, "registros.json"));
        Assert.Equal(("FbStudio.Profiles", 1, 2), (plano.Format, plano.Version, plano.Count));
        var contenido = ProfileBackup.Open(plano, null);
        Assert.Equal(["Ventas", "Pruebas"], contenido.Profiles.Select(p => p.Name));
        Assert.Equal("Turnos", contenido.Areas[Ventas].Areas.Single().Name);

        // El cifrado deriva la clave con «FbStudio.ProfilesBackup»: si esa constante cambiara, la frase no lo abriría.
        var cifrado = ProfileBackup.Read(Path.Combine(Antes, "registros-cifrado.json"));
        Assert.True(cifrado.IsEncrypted);
        var abierto = ProfileBackup.Open(cifrado, Frase);
        Assert.Equal(["Ventas", "Pruebas"], abierto.Profiles.Select(p => p.Name));
        Assert.Equal("clave-uno", abierto.Passwords[Ventas]);
        Assert.False(abierto.Passwords.ContainsKey(Pruebas));
    }

    [Fact]
    public void La_sesion_cifrada_de_antes_se_abre()
    {
        // La clave del llavero (Linux y macOS) que usó la versión de antes; las subclaves salen de «FbStudio.History».
        var clave = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var sesion = new SessionStore(Path.Combine(Antes, "aes"), new AesDataProtector(clave)).Load();

        Assert.NotNull(sesion);
        Assert.Equal(1, sesion.Selected);
        Assert.Equal([new SessionTab(Ventas, "Consulta 1", null, "SELECT * FROM CLIENTES"), new SessionTab(null, "uno.sql", "C:/sql/uno.sql", null)],
            sesion.Tabs);
    }
}
