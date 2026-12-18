using System.Runtime.CompilerServices;
using DbStudio.Core.Profiles;
using DbStudio.Core.Security;
using DbStudio.Firebird.Ui.Resources;
using DbStudio.Ui.ViewModels;

namespace DbStudio.Firebird.Ui.ViewModels;

/// <summary>
/// Las pestañas solo de Firebird en la ventana: abrir el monitoreo, el trace, las estadísticas, el mantenimiento y la
/// seguridad de una base (una pestaña por base; si ya está abierta, se elige), registrar la copia que deja un restore o
/// una base vacía, y los diálogos que piden esas pestañas (los engancha la vista, ver <see cref="Views.FirebirdScreens"/>).
/// </summary>
public static class FirebirdTabs
{
    /// <summary>Los diálogos de cada ventana; sin vista (pruebas), los de por defecto no abren nada.</summary>
    private sealed class Dialogs
    {
        public Func<MonitorQueryEditorViewModel, Task<bool>> EditMonitorQueryAsync = _ => Task.FromResult(false);
        public Func<UserDialogRequest, Task<UserEdit?>> EditUserAsync = _ => Task.FromResult<UserEdit?>(null);
    }

    private static readonly ConditionalWeakTable<MainWindowViewModel, Dialogs> DialogsOf = [];

    extension(MainWindowViewModel vm)
    {
        /// <summary>La vista abre el editor de una consulta propia del monitoreo; true si se guardó.</summary>
        public Func<MonitorQueryEditorViewModel, Task<bool>> EditMonitorQueryAsync
        {
            get => DialogsOf.GetOrCreateValue(vm).EditMonitorQueryAsync;
            set => DialogsOf.GetOrCreateValue(vm).EditMonitorQueryAsync = value;
        }

        /// <summary>La vista pide los datos de un usuario nuevo o cambiado (F-28); null si se cancela.</summary>
        public Func<UserDialogRequest, Task<UserEdit?>> EditUserAsync
        {
            get => DialogsOf.GetOrCreateValue(vm).EditUserAsync;
            set => DialogsOf.GetOrCreateValue(vm).EditUserAsync = value;
        }
    }

    /// <summary>
    /// Mantenimiento de la base (backup, restore, base vacía, validación, sweep): una pestaña por base; si ya está
    /// abierta, la elige. Sin base, usa la de la pestaña elegida.
    /// </summary>
    public static MaintenanceTabViewModel? OpenMaintenance(this MainWindowViewModel vm, ConnectionProfile? profile = null, MaintenanceTask? task = null)
    {
        profile ??= vm.SelectedProfile;
        if (profile is null)
        {
            vm.Notify(FirebirdStrings.MaintPickDatabase);
            return null;
        }
        profile = vm.Profiles.FirstOrDefault(p => p.Id == profile.Id) ?? profile;
        var tab = vm.Tabs.OfType<MaintenanceTabViewModel>().FirstOrDefault(m => m.Profile?.Id == profile.Id);
        if (tab is null)
        {
            tab = new MaintenanceTabViewModel(vm, profile) { Kind = EditorTabKind.Maintenance };
            vm.Tabs.Add(tab);
            _ = tab.LoadAsync();
        }
        if (task is { } t && !tab.IsRunning) tab.SelectedTaskIndex = (int)t;
        vm.SelectedTab = tab;
        return tab;
    }

    /// <summary>
    /// Registra una base que salió de otra (restore, base vacía): mismo servidor, usuario, contraseña y carpeta; una
    /// copia de producción queda como prueba. El nombre lleva el del archivo.
    /// </summary>
    public static ConnectionProfile RegisterCopy(this MainWindowViewModel vm, ConnectionProfile profile, string database)
    {
        var profiles = vm.ProfileStore;
        var names = profiles.Load().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = $"{profile.Name} · {MaintenanceTabViewModel.Split(database).Name}";
        for (var n = 2; names.Contains(name); n++) name = $"{profile.Name} · {MaintenanceTabViewModel.Split(database).Name} ({n})";
        var copy = profile with
        {
            Id = Guid.NewGuid(),
            Name = name,
            Database = database,
            Environment = profile.IsProduction ? ProfileEnvironment.Prueba : profile.Environment,
        };
        profiles.Upsert(copy, profiles.GetPassword(profile.Id));
        vm.ReloadProfiles();
        return copy;
    }

    /// <summary>La pestaña de trace de una base (F-24): una por base; si ya está abierta, se elige.</summary>
    public static TraceTabViewModel? OpenTrace(this MainWindowViewModel vm, ConnectionProfile? profile = null)
    {
        profile ??= vm.SelectedProfile;
        if (profile is null)
        {
            vm.Notify(FirebirdStrings.TracePickDatabase);
            return null;
        }
        profile = vm.Profiles.FirstOrDefault(p => p.Id == profile.Id) ?? profile;
        var tab = vm.Tabs.OfType<TraceTabViewModel>().FirstOrDefault(t => t.Profile?.Id == profile.Id);
        if (tab is null)
        {
            tab = new TraceTabViewModel(vm, profile) { Kind = EditorTabKind.Trace };
            vm.Tabs.Add(tab);
        }
        vm.SelectedTab = tab;
        return tab;
    }

    /// <summary>Usuarios y permisos de una base (F-28): una pestaña por base; si ya está abierta, se elige.</summary>
    public static SecurityTabViewModel? OpenSecurity(this MainWindowViewModel vm, ConnectionProfile? profile = null)
    {
        profile ??= vm.SelectedProfile;
        if (profile is null)
        {
            vm.Notify(FirebirdStrings.SecPickDatabase);
            return null;
        }
        profile = vm.Profiles.FirstOrDefault(p => p.Id == profile.Id) ?? profile;
        var tab = vm.Tabs.OfType<SecurityTabViewModel>().FirstOrDefault(t => t.Profile?.Id == profile.Id);
        if (tab is null)
        {
            tab = new SecurityTabViewModel(vm, profile) { Kind = EditorTabKind.Security };
            vm.Tabs.Add(tab);
            _ = tab.LoadAsync();
        }
        vm.SelectedTab = tab;
        return tab;
    }

    /// <summary>
    /// Monitoreo de la base (F-1): una pestaña por base; si ya está abierta, la elige. Sin base, usa la de la pestaña
    /// elegida.
    /// </summary>
    public static MonitorTabViewModel? OpenMonitor(this MainWindowViewModel vm, ConnectionProfile? profile = null)
    {
        profile ??= vm.SelectedProfile;
        if (profile is null)
        {
            vm.Notify(FirebirdStrings.MonitorPickDatabase);
            return null;
        }
        if (vm.Tabs.OfType<MonitorTabViewModel>().FirstOrDefault(m => m.Profile?.Id == profile.Id) is { } existing)
        {
            vm.SelectedTab = existing;
            return existing;
        }
        var tab = new MonitorTabViewModel(vm, profile) { Kind = EditorTabKind.Monitor };
        vm.Tabs.Add(tab);
        vm.SelectedTab = tab;
        _ = tab.RefreshAsync();
        return tab;
    }

    /// <summary>
    /// Estadísticas de la base (gstat): una pestaña por base; si ya está abierta, la elige y vuelve a leer el
    /// encabezado. Al abrirse lee el encabezado (una página, instantáneo). Sin base, usa la de la pestaña elegida.
    /// </summary>
    public static StatisticsTabViewModel? OpenStatistics(this MainWindowViewModel vm, ConnectionProfile? profile = null)
    {
        profile ??= vm.SelectedProfile;
        if (profile is null)
        {
            vm.Notify(FirebirdStrings.StatsPickDatabase);
            return null;
        }
        profile = vm.Profiles.FirstOrDefault(p => p.Id == profile.Id) ?? profile;
        if (vm.Tabs.OfType<StatisticsTabViewModel>().FirstOrDefault(s => s.Profile?.Id == profile.Id) is { } existing)
        {
            vm.SelectedTab = existing;
            _ = existing.ReadHeaderAsync();
            return existing;
        }
        var tab = new StatisticsTabViewModel(vm, profile) { Kind = EditorTabKind.Statistics };
        vm.Tabs.Add(tab);
        vm.SelectedTab = tab;
        _ = tab.ReadHeaderAsync();
        return tab;
    }
}
