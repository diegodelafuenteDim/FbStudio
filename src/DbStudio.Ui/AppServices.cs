using DbStudio.Core.Engine;
using DbStudio.Core.Profiles;
using DbStudio.Core.Sql;
using DbStudio.Workspace;

namespace DbStudio.Ui;

/// <summary>
/// Composición de dependencias (chica a propósito: sin contenedor de DI hasta que haga falta): los archivos del usuario y
/// el motor con sus pantallas, que registra el ejecutable al arrancar (<see cref="Register"/>).
/// </summary>
public static class AppServices
{
    private static IDatabaseEngine? _engine;
    private static IEngineScreens? _screens;

    /// <summary>Lo llama el ejecutable al arrancar, antes de abrir ventanas: el motor de la app y sus pantallas propias.</summary>
    public static void Register(IDatabaseEngine engine, IEngineScreens screens)
    {
        _engine = engine;
        _screens = screens;
    }

    /// <summary>El motor de base de datos de la app: crea las sesiones y las lecturas de las pantallas comunes.</summary>
    public static IDatabaseEngine Engine =>
        _engine ?? throw new InvalidOperationException("El ejecutable no registró el motor (AppServices.Register).");

    /// <summary>Las pantallas propias del motor: sus entradas en los menús, las vistas de sus pestañas y sus diálogos.</summary>
    public static IEngineScreens Screens =>
        _screens ?? throw new InvalidOperationException("El ejecutable no registró las pantallas del motor (AppServices.Register).");

    /// <summary>El motor de un registro. Hoy hay uno solo.</summary>
    public static IDatabaseEngine EngineFor(ConnectionProfile profile) => Engine;

    /// <summary>El SQL del motor de un registro; sin registro (una pestaña sin base), el del motor de la app.</summary>
    public static ISqlDialect DialectFor(ConnectionProfile? profile) => (profile is null ? Engine : EngineFor(profile)).Dialect;

    /// <summary>Lo que tiene el motor de la app además de lo de todos: la interfaz muestra solo eso.</summary>
    public static bool Has(EngineFeatures feature) => Engine.Features.HasFlag(feature);

    /// <summary>
    /// La carpeta de los archivos del usuario: la del producto (%APPDATA%\FbStudio, %APPDATA%\PgWorks), con sus
    /// registros, contraseñas, historial, opciones y errors.log.
    /// </summary>
    public static string DataFolder => ProfileStore.FolderFor(AppInfo.Name);

    /// <summary>
    /// Dónde se guardan las contraseñas: DPAPI en Windows, el Llavero en macOS y el llavero del escritorio en Linux
    /// (GNOME Keyring, KWallet… con libsecret-tools), con el nombre del producto. Sin llavero, solo en memoria mientras
    /// FbStudio está abierto: nunca en claro.
    /// </summary>
    public static ISecretStore CreateSecretStore(string folder)
    {
        if (OperatingSystem.IsWindows()) return new DpapiSecretStore(Path.Combine(folder, "secrets"));
        if (OperatingSystem.IsMacOS() && MacKeychainStore.IsAvailable()) return new MacKeychainStore(AppInfo.Name);
        if (OperatingSystem.IsLinux() && LinuxSecretStore.IsAvailable()) return new LinuxSecretStore(product: AppInfo.Name);
        return new MemorySecretStore();
    }

    public static ProfileStore CreateProfileStore(string? folder = null)
    {
        folder ??= DataFolder;
        return new ProfileStore(folder, CreateSecretStore(folder));
    }

    /// <summary>Opciones del sistema (settings.json, junto a los perfiles).</summary>
    public static SettingsStore CreateSettingsStore(string? folder = null) => new(folder ?? DataFolder);

    /// <summary>Consultas propias del monitoreo (monitor-queries.json, junto a los perfiles).</summary>
    public static MonitorQueryStore CreateMonitorQueryStore(string? folder = null) => new(folder ?? DataFolder, Engine.Dialect);

    /// <summary>Orden y anchos de las columnas de la pestaña Datos por tabla (grid-layouts.json, junto a los perfiles).</summary>
    public static GridLayoutStore CreateGridLayoutStore(string? folder = null) => new(folder ?? DataFolder);

    /// <summary>Áreas de cada base (F-9): areas\&lt;id&gt;.json junto a los perfiles, o el archivo compartido que elija la base.</summary>
    public static AreaStore CreateAreaStore(string? folder = null) => new(folder ?? DataFolder);

    /// <summary>
    /// Historial cifrado; la retención es una opción del sistema (90 días por defecto). En Windows con DPAPI; en Linux y
    /// macOS con AES y su clave en el llavero. Sin llavero no hay historial (null): no se podría volver a leer.
    /// </summary>
    public static HistoryStore? CreateHistoryStore(string? folder = null, int retentionDays = 90)
    {
        folder ??= DataFolder;
        return Protector(folder) is { } protector ? new HistoryStore(Path.Combine(folder, "history.db"), protector, TimeSpan.FromDays(retentionDays)) : null;
    }

    /// <summary>
    /// Las llamadas de los asistentes al conector MCP (D-117), con lo que pidieron cifrado como el historial; la retención
    /// es la del historial.
    /// </summary>
    public static McpCallLog CreateMcpCallLog(string? folder = null, int retentionDays = 90)
    {
        folder ??= DataFolder;
        return new McpCallLog(folder, Protector(folder), TimeSpan.FromDays(retentionDays));
    }

    /// <summary>Las pestañas de la última vez, cifradas como el historial (sin cifrado, solo en memoria).</summary>
    public static SessionStore CreateSessionStore(string? folder = null)
    {
        folder ??= DataFolder;
        return new SessionStore(folder, Protector(folder));
    }

    private static IDataProtector? Protector(string folder) => OperatingSystem.IsWindows()
        ? new DpapiDataProtector()
        : CreateSecretStore(folder) is { IsPersistent: true } secrets ? AesDataProtector.FromSecretStore(secrets) : null;
}
