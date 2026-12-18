using Avalonia.Headless;
using Avalonia.Threading;
using DbStudio.Core.Profiles;
using DbStudio.Firebird;
using DbStudio.Firebird.Tests;
using DbStudio.Ui;
using DbStudio.Ui.ViewModels;
using DbStudio.Ui.Views;
using FirebirdSql.Data.FirebirdClient;

namespace FbStudio.App.Tests;

/// <summary>
/// Una consulta que quedó sin base al desconectar (D-123) y recibe otra base tiene que ejecutar en la nueva: con doble
/// clic en el árbol o con la lista de la franja. Contra Firebird 3 en Docker.
/// </summary>
[Collection(nameof(UiCollection))]
public sealed class ReconnectRunTests(FirebirdFixture fb, HeadlessFixture ui) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fbstudio-tests-" + Guid.NewGuid().ToString("N"));

    /// <summary>Otra base de verdad (otro archivo), con una tabla que la de siempre no tiene.</summary>
    private async Task<ConnectionProfile> OtherDatabaseAsync()
    {
        var profile = fb.Profile with { Id = Guid.NewGuid(), Name = "Otra base", Database = $"/firebird/data/otra_{Guid.NewGuid():N}.fdb", User = "SYSDBA" };
        await FbConnection.CreateDatabaseAsync(FbConnectionFactory.ConnectionString(profile, fb.Password), 8192, true, true);
        await using var c = FbConnectionFactory.Create(profile, fb.Password, "test");
        await c.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        await using (var cmd = new FbCommand("CREATE TABLE SOLO_EN_LA_OTRA (ID INTEGER)", c, tx)) await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return profile;
    }

    private (MainWindow Window, MainWindowViewModel Vm) Open(ConnectionProfile? other = null)
    {
        var store = AppServices.CreateProfileStore(_folder);
        store.Upsert(fb.Profile, fb.Password);
        if (other is not null) store.Upsert(other, fb.Password);
        var vm = new MainWindowViewModel(store, AppServices.CreateHistoryStore(_folder), AppServices.CreateSettingsStore(_folder));
        var window = new MainWindow { DataContext = vm, Width = 1400, Height = 900 };
        window.Show();
        vm.NewQueryTab(vm.Profiles.Single(p => p.Id == fb.Profile.Id));
        Pump();
        return (window, vm);
    }

    private static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    [Theory]
    [InlineData(true)]   // doble clic en la otra base del árbol
    [InlineData(false)]  // la lista de la franja
    public Task Despues_de_desconectar_ejecuta_en_la_base_nueva(bool fromTree) => ui.Session.DispatchAsync(async () =>
    {
        var other = await OtherDatabaseAsync();
        var (w, vm) = Open(other);
        vm.ConfirmActionAsync = _ => Task.FromResult(true);
        var query = vm.SelectedTab!;
        w.Editor.Text = "SELECT 1 AS UNO FROM RDB$DATABASE";
        await w.RunAsync();
        Assert.Equal(1, query.Rows.Count);

        // «Cerré esa base»: la consulta queda abierta, sin base y con su texto.
        Assert.True(await vm.DisconnectAsync(fb.Profile));
        Assert.Null(query.Profile);
        Assert.Same(query, vm.SelectedTab);

        // «Abrí otra».
        if (fromTree)
        {
            var db = vm.Tree.Rows.Single(n => n.Kind == TreeNodeKind.Database && n.Profile!.Id == other.Id);
            await vm.Tree.ActivateAsync(db);
        }
        else
        {
            Assert.True(await vm.ChooseDatabaseAsync(query, other));
        }
        Pump();
        Assert.Same(query, vm.SelectedTab);
        Assert.Equal(other.Id, query.Profile!.Id);

        // «Quise ejecutar»: corre en la base nueva (la tabla solo existe ahí).
        w.Editor.Text = "SELECT COUNT(*) AS CUANTAS FROM SOLO_EN_LA_OTRA";
        await w.RunAsync();
        Pump();
        Assert.False(query.IsRunning);
        Assert.DoesNotContain("Error", query.Status);
        Assert.Equal(1, query.Rows.Count);
        Assert.Equal(0, Convert.ToInt32(query.Rows[0][0]));
        Assert.Equal("CUANTAS", query.LastColumns.Single().Name);
        // Y se ve: la pestaña Resultados elegida, la grilla con la fila nueva y la barra de estado con lo que hizo.
        Assert.Equal(0, query.SelectedResultTab);
        Assert.StartsWith("1 filas", query.Status);
        Assert.True(w.ResultsGrid.CellsDrawnLastFrame > 0, "la grilla no dibujó celdas");
        Assert.Equal(1, w.ResultsGrid.VisibleRowCount);
        w.Close();
    }, CancellationToken.None);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
