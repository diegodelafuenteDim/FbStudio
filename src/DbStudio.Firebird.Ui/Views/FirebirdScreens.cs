using Avalonia.Controls;
using DbStudio.Core.Metadata;
using DbStudio.Core.Profiles;
using DbStudio.Core.Security;
using DbStudio.Core.Sql;
using DbStudio.Firebird.Ui.Resources;
using DbStudio.Firebird.Ui.ViewModels;
using DbStudio.Ui;
using DbStudio.Ui.Resources;
using DbStudio.Ui.ViewModels;
using DbStudio.Ui.Views;
using Material.Icons;
using static DbStudio.Ui.Views.MenuItems;

namespace DbStudio.Firebird.Ui.Views;

/// <summary>
/// Las pantallas solo de Firebird en la interfaz común: Monitoreo, Trace, Estadísticas, Mantenimiento, Usuarios y
/// permisos y Datos del servidor, con sus entradas en el menú Herramientas y en el menú del árbol, y las notas de las
/// órdenes de isql en un script. El ejecutable de FbStudio las registra junto con el motor.
/// </summary>
public sealed class FirebirdScreens : IEngineScreens
{
    /// <summary>Se arma cada vez: los textos salen en el idioma de la interfaz del momento en que se arma la ventana.</summary>
    public IReadOnlyList<EngineMenuEntry> ToolsMenu =>
    [
        new("MenuMonitor", FirebirdStrings.MenuMonitor, MaterialIconKind.MonitorDashboard, "MenuOpenDiagram", (vm, p) => vm.OpenMonitor(p)),
        new("MenuStatistics", FirebirdStrings.MenuStatistics, MaterialIconKind.ChartBoxOutline, "MenuAreas", (vm, p) => vm.OpenStatistics(p)),
        new("MenuMaintenance", FirebirdStrings.MenuMaintenance, MaterialIconKind.DatabaseCogOutline, "MenuAreas", (vm, p) => vm.OpenMaintenance(p)),
        new("MenuTrace", FirebirdStrings.MenuTrace, MaterialIconKind.TimelineClockOutline, "MenuAreas", (vm, p) => vm.OpenTrace(p)),
        new("MenuSecurity", FirebirdStrings.MenuSecurity, MaterialIconKind.AccountKeyOutline, "MenuAreas", (vm, p) => vm.OpenSecurity(p)),
    ];

    public EngineDatabaseMenu DatabaseMenu(MainWindow window, MainWindowViewModel vm, ConnectionProfile profile) => new(
        ToolsFirst:
        [
            Item(FirebirdStrings.TreeMonitor, MenuItems.Run(() => vm.OpenMonitor(profile))),
            Item(FirebirdStrings.TreeTrace, MenuItems.Run(() => vm.OpenTrace(profile))),
            Item(FirebirdStrings.TreeStatistics, MenuItems.Run(() => vm.OpenStatistics(profile))),
            Item(FirebirdStrings.TreeSecurity, MenuItems.Run(() => vm.OpenSecurity(profile))),
        ],
        ToolsLast: [Item(FirebirdStrings.TreeServerDetails, () => ShowServerDetailsAsync(window, vm, profile))],
        Groups:
        [
            Group(FirebirdStrings.TreeGroupMaintenance,
                Item(FirebirdStrings.MaintTaskBackup, MenuItems.Run(() => vm.OpenMaintenance(profile, MaintenanceTask.Backup))),
                Item(FirebirdStrings.MaintTaskRestore, MenuItems.Run(() => vm.OpenMaintenance(profile, MaintenanceTask.Restore))),
                Item(FirebirdStrings.MaintTaskNBackup, MenuItems.Run(() => vm.OpenMaintenance(profile, MaintenanceTask.NBackup))),
                Item(FirebirdStrings.MaintTaskValidate, MenuItems.Run(() => vm.OpenMaintenance(profile, MaintenanceTask.Validate))),
                Item(FirebirdStrings.MaintTaskSweep, MenuItems.Run(() => vm.OpenMaintenance(profile, MaintenanceTask.Sweep))),
                Item(FirebirdStrings.MaintTaskEmptyCopy, MenuItems.Run(() => vm.OpenMaintenance(profile, MaintenanceTask.EmptyCopy))),
                Item(FirebirdStrings.MaintTaskProperties, MenuItems.Run(() => vm.OpenMaintenance(profile, MaintenanceTask.Properties)))),
        ]);

    public IReadOnlyList<Control> ObjectMenu(MainWindowViewModel vm, TreeNode node, DbObject obj) =>
        GrantKind(obj.Kind) is { } grantKind
            ?
            [
                Item(FirebirdStrings.TreePermissions, async () =>
                {
                    if (vm.OpenSecurity(node.DatabaseNode!.Profile!) is not { } security) return;
                    await security.Working;
                    security.ShowObject(grantKind, obj.Name);
                }),
            ]
            : [];

    public Control? ViewFor(EditorTabViewModel tab) => tab switch
    {
        MonitorTabViewModel => new MonitorTabView { DataContext = tab },
        StatisticsTabViewModel => new StatisticsTabView { DataContext = tab },
        MaintenanceTabViewModel => new MaintenanceTabView { DataContext = tab },
        TraceTabViewModel => new TraceTabView { DataContext = tab },
        SecurityTabViewModel => new SecurityTabView { DataContext = tab },
        _ => null,
    };

    public string? ManualChapter(EditorTabViewModel tab) => tab switch
    {
        MonitorTabViewModel or TraceTabViewModel or StatisticsTabViewModel => "06-monitoring",
        MaintenanceTabViewModel or SecurityTabViewModel => "07-maintenance",
        _ => null,
    };

    public Task? Run(EditorTabViewModel tab) => tab switch
    {
        MaintenanceTabViewModel or TraceTabViewModel => Task.CompletedTask,
        MonitorTabViewModel monitor => monitor.RefreshAsync(),
        SecurityTabViewModel security => security.RefreshAsync(),
        StatisticsTabViewModel stats => stats.ReadHeaderAsync(),
        _ => null,
    };

    public void Attach(MainWindow window, MainWindowViewModel vm)
    {
        vm.EditMonitorQueryAsync = editor => new MonitorQueryWindow(editor).ShowDialog<bool>(window);
        vm.EditUserAsync = request => new UserDialog(request).ShowDialog<UserEdit?>(window);
    }

    public string ClientCommandNote(IsqlCommand command, ConnectionProfile profile, bool bail) => IsqlNotes.Note(command, profile, bail);

    public string ClientCommandAlone(IsqlCommand command, ConnectionProfile profile) => IsqlNotes.Alone(command, profile);

    /// <summary>El registro de Firebird: puerto 3050, la base por alias o ruta, WireCrypt y el charset de la conexión.</summary>
    public ConnectionForm ConnectionForm => new(
        DefaultPort: 3050,
        HostPlaceholder: "firebird.miempresa.local",
        DatabaseLabel: Strings.ProfileDatabase,
        HasCharset: true,
        EncryptionLabel: Strings.ProfileWireCrypt,
        EncryptionModes:
        [
            (WireCryptMode.Enabled, Strings.WireCryptEnabled),
            (WireCryptMode.Required, Strings.WireCryptRequired),
            (WireCryptMode.Disabled, Strings.WireCryptDisabled),
        ],
        ProductionRequiresEncryption: Strings.ProfileProductionRequiresCrypt);

    /// <summary>Los objetos que reciben permisos («Permisos…» en el árbol), con su tipo para la pestaña de seguridad.</summary>
    private static GrantObjectKind? GrantKind(DbObjectKind kind) => kind switch
    {
        DbObjectKind.Table => GrantObjectKind.Table,
        DbObjectKind.View => GrantObjectKind.View,
        DbObjectKind.Procedure => GrantObjectKind.Procedure,
        DbObjectKind.Function => GrantObjectKind.Function,
        DbObjectKind.Package => GrantObjectKind.Package,
        DbObjectKind.Generator => GrantObjectKind.Generator,
        DbObjectKind.Exception => GrantObjectKind.Exception,
        _ => null,
    };

    /// <summary>«Datos del servidor…»: la ventana se abre enseguida y se llena cuando contesta el servidor (F-16).</summary>
    private static async Task ShowServerDetailsAsync(Window owner, MainWindowViewModel vm, ConnectionProfile profile)
    {
        if (vm.ProfileStore.GetPassword(profile.Id) is not { } password)
        {
            vm.Notify(string.Format(Strings.NoSavedPassword, profile.Name));
            return;
        }
        var loading = ServerProbe.DetailsAsync(profile, password);
        await new ServerDialog(profile.Name, $"{profile.Host}:{profile.Port}", loading).ShowDialog(owner);
    }
}
