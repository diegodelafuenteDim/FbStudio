using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using DbStudio.Core.Metadata;
using DbStudio.Firebird.Tests;
using DbStudio.Firebird.Ui.ViewModels;
using DbStudio.Ui;
using DbStudio.Ui.ResultGrid;
using DbStudio.Ui.ViewModels;
using DbStudio.Ui.Views;

namespace FbStudio.App.Tests;

/// <summary>
/// Capturas de referencia de las pantallas principales. Sirven para comparar antes y después de una reorganización del
/// código: por cada pantalla queda una imagen y un volcado de texto del árbol lógico (controles, nombres, textos, menús).
/// Solo corre con la variable de entorno <c>FBS_CAPTURAS</c>, que dice en qué carpeta se guardan; sin ella no hace nada.
/// </summary>
[Collection(nameof(UiCollection))]
public sealed partial class CapturasTests(FirebirdFixture fb, HeadlessFixture ui) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fbstudio-capturas-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public Task Capturas_de_las_pantallas_principales() => ui.Session.DispatchAsync(async () =>
    {
        if (Environment.GetEnvironmentVariable("FBS_CAPTURAS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);

        var store = AppServices.CreateProfileStore(_folder);
        store.Upsert(fb.Profile, fb.Password);
        var vm = new MainWindowViewModel(store, AppServices.CreateHistoryStore(_folder), AppServices.CreateSettingsStore(_folder),
            AppServices.CreateMonitorQueryStore(_folder));
        var w = new MainWindow { DataContext = vm, Width = 1400, Height = 900 };
        w.Show();
        var profile = vm.Profiles.Single();
        try
        {
            vm.NewQueryTab(profile);
            await Settle();
            Save(w, dir, "00-inicio");

            var db = vm.Tree.Rows.Single(n => n.Kind == TreeNodeKind.Database);
            await vm.Tree.ActivateAsync(db);
            var tables = vm.Tree.Rows.Single(n => n.Kind == TreeNodeKind.Category && n.Category == DbObjectKind.Table);
            await vm.Tree.ToggleAsync(tables);
            w.Editor.Text = "SELECT * FROM TURNOS WHERE ID <= 30 ORDER BY ID";
            await w.RunAsync();
            await Settle();
            Save(w, dir, "01-consulta");

            vm.SelectedTab!.SelectedResultTab = EditorTabViewModel.PlanTab;
            await Settle();
            Save(w, dir, "02-plan");

            var table = (await vm.OpenObjectAsync(profile, new DbObject(DbObjectKind.Table, "TURNOS")))!;
            await Settle();
            Save(w, dir, "03-tabla-ddl");

            table.SelectedResultTab = EditorTabViewModel.DataTab;
            for (var i = 0; i < 500 && !(table.Data!.IsLoaded && !table.Data.IsBusy); i++) await Settle(20);
            await Settle();
            Save(w, dir, "04-tabla-datos");

            await vm.OpenObjectAsync(profile, new DbObject(DbObjectKind.Procedure, "P_CONTAR"));
            await Settle();
            Save(w, dir, "05-procedimiento");

            vm.OpenMonitor(profile);
            await Settle(3000);
            Save(w, dir, "06-monitoreo");

            vm.OpenTrace(profile);
            await Settle();
            Save(w, dir, "07-trace");

            vm.OpenStatistics(profile);
            await Settle();
            Save(w, dir, "08-estadisticas");

            vm.OpenMaintenance(profile);
            await Settle(3000);
            Save(w, dir, "09-mantenimiento");

            vm.OpenSecurity(profile);
            await Settle(3000);
            Save(w, dir, "10-seguridad");

            var options = new OptionsWindow(new OptionsViewModel(vm.Options)) { Width = 900, Height = 700 };
            options.Show();
            await Settle();
            Save(options, dir, "11-opciones");
            options.Close();

            var profiles = new ProfilesWindow(store, profile.Id) { Width = 900, Height = 700 };
            profiles.Show();
            await Settle();
            Save(profiles, dir, "12-perfiles");
            profiles.Close();
        }
        finally
        {
            w.Close();
            await Settle();
        }
    }, CancellationToken.None);

    /// <summary>Deja correr la interfaz un rato: cargas en segundo plano, refrescos y el dibujo del cuadro.</summary>
    private static async Task Settle(int ms = 800)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        } while (sw.ElapsedMilliseconds < ms);
    }

    private void Save(Window window, string dir, string name)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using (var frame = window.CaptureRenderedFrame()) frame?.Save(Path.Combine(dir, name + ".png"));
        File.WriteAllText(Path.Combine(dir, name + ".txt"), Normalize(Dump(window)), new UTF8Encoding(false));
    }

    /// <summary>
    /// El árbol lógico visible: tipo, nombre, texto o encabezado, atajo y si está deshabilitado. Una línea por control,
    /// con sangría por nivel. Con eso dos versiones se comparan con un diff de texto.
    /// </summary>
    internal static string Dump(ILogical root)
    {
        var sb = new StringBuilder();
        void Walk(ILogical node, int depth)
        {
            if (node is Visual { IsVisible: false }) return;
            sb.Append(' ', depth * 2).Append(node.GetType().Name);
            if (node is Control { Name.Length: > 0 } named) sb.Append(" #").Append(named.Name);
            var text = node switch
            {
                AvaloniaEdit.TextEditor editor => editor.Text,
                TextBlock block => block.Text,
                TextBox box => box.Text,
                MenuItem item => item.Header as string,
                HeaderedContentControl headed => headed.Header as string,
                HeaderedItemsControl headed => headed.Header as string,
                ContentControl content => content.Content as string,
                _ => null,
            };
            if (!string.IsNullOrEmpty(text)) sb.Append(" «").Append(text.Replace("\r", "").Replace("\n", "⏎")).Append('»');
            if (node is MenuItem { InputGesture: { } gesture }) sb.Append(" [").Append(gesture).Append(']');
            if (node is ToggleButton { IsChecked: true }) sb.Append(" (marcado)");
            if (node is SelectingItemsControl { SelectedIndex: >= 0 } selecting) sb.Append(" (elegido ").Append(selecting.SelectedIndex).Append(')');
            if (node is DrawnGrid grid) sb.Append(" (filas ").Append(grid.DisplayCount).Append(')');
            if (node is Avalonia.Input.InputElement { IsEnabled: false }) sb.Append(" (deshabilitado)");
            sb.Append('\n');
            foreach (var child in node.LogicalChildren) Walk(child, depth + 1);
        }
        Walk(root, 0);
        return sb.ToString();
    }

    /// <summary>Saca lo que cambia de una corrida a otra: el puerto del contenedor, la carpeta temporal, horas y duraciones.</summary>
    private string Normalize(string text)
    {
        text = text.Replace(_folder, "<carpeta>").Replace(":" + fb.Profile.Port, ":<puerto>").Replace(fb.Profile.Database, "<base>");
        text = Hour().Replace(text, "<hora>");
        return Duration().Replace(text, "<duración>");
    }

    [GeneratedRegex(@"\b\d{1,2}:\d{2}(:\d{2})?\b")]
    private static partial Regex Hour();

    [GeneratedRegex(@"\b\d+(?:[.,]\d+)?\s?(?:ms|s|seg|min)\b")]
    private static partial Regex Duration();

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
