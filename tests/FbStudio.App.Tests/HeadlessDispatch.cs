using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using DbStudio.Ui.ViewModels;
using DbStudio.Ui.Views;

namespace FbStudio.App.Tests;

internal static class HeadlessDispatch
{
    /// <summary>Lo que puede tardar en cerrar sus conexiones una ventana al terminar la prueba.</summary>
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Tiempo máximo de una prueba de UI: 3 min (la más larga tarda unos 12 s; con las capturas, unos 20 s), o los
    /// segundos de FBS_TIEMPO_MAXIMO_PRUEBA.
    /// </summary>
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(
        int.TryParse(Environment.GetEnvironmentVariable("FBS_TIEMPO_MAXIMO_PRUEBA"), out var seconds) && seconds > 0 ? seconds : 180);

    private static string? s_stuck;

    /// <summary>Si una prueba pasó el tiempo máximo y dejó tomado el hilo de UI (la sesión ya no se puede cerrar).</summary>
    public static bool IsStuck => s_stuck is not null;

    /// <summary>
    /// Corre un test async en el hilo de UI y lo espera hasta el final.
    /// <see cref="HeadlessUnitTestSession"/> no tiene una sobrecarga para <c>Func&lt;Task&gt;</c>: una lambda async sin valor
    /// cae en <c>Dispatch&lt;TResult&gt;(Func&lt;TResult&gt;)</c> con TResult = Task, y el test termina en el primer await sin
    /// ver los Assert que siguen. Devolviendo un valor se usa la sobrecarga de <c>Func&lt;Task&lt;TResult&gt;&gt;</c>, que sí espera.
    /// <para>
    /// Al terminar (pase o falle) espera a que las ventanas principales que abrió la prueba cierren sus conexiones. Hace
    /// falta porque la sesión headless descarta el hilo de UI de cada prueba al terminarla: lo que la ventana seguía
    /// cerrando por su cuenta (<c>w.Close()</c> sin esperar) no vuelve a correr, y sus conexiones quedaban abiertas
    /// en el Firebird de Docker hasta el final de la corrida.
    /// </para>
    /// <para>
    /// Si la prueba pasa de <see cref="TestTimeout"/>, falla con lo que hay en el servidor en ese momento, y las pruebas de
    /// UI que siguen fallan enseguida (el hilo de UI sigue tomado): la corrida termina en vez de quedar colgada.
    /// </para>
    /// </summary>
    public static async Task DispatchAsync(this HeadlessUnitTestSession session, Func<Task> test, CancellationToken ct,
        [CallerMemberName] string testName = "")
    {
        if (s_stuck is { } stuck)
            throw new InvalidOperationException($"No se corre: la prueba {stuck} pasó el tiempo máximo y dejó tomado el hilo de UI.");
        var run = session.Dispatch(async () =>
        {
            var opened = new List<MainWindow>();
            using (Window.WindowOpenedEvent.AddClassHandler<MainWindow>((w, _) => opened.Add(w)))
            {
                try
                {
                    await test();
                }
                catch
                {
                    await CloseConnectionsAsync(opened, throwOnTimeout: false); // el error de la prueba es el que importa
                    throw;
                }
                await CloseConnectionsAsync(opened, throwOnTimeout: true);
            }
            return true;
        }, ct);
        if (await Task.WhenAny(run, Task.Delay(TestTimeout, CancellationToken.None)) != run)
        {
            s_stuck = testName;
            throw new TimeoutException($"La prueba {testName} no terminó en {TestTimeout.TotalSeconds:N0} s. En el Firebird de Docker:"
                                       + Environment.NewLine + await DockerFirebirdState.DescribeAsync(TimeSpan.FromSeconds(20)));
        }
        await run;
    }

    /// <summary>Lo mismo para una prueba sin await.</summary>
    public static Task DispatchAsync(this HeadlessUnitTestSession session, Action test, CancellationToken ct,
        [CallerMemberName] string testName = "") =>
        session.DispatchAsync(() =>
        {
            test();
            return Task.CompletedTask;
        }, ct, testName);

    /// <summary>
    /// Cierra las sesiones de cada ventana: si la prueba ya la cerró, espera esa misma limpieza (se hace una sola vez);
    /// si la dejó abierta, la hace ahora.
    /// </summary>
    private static async Task CloseConnectionsAsync(List<MainWindow> windows, bool throwOnTimeout)
    {
        foreach (var vm in windows.Select(w => w.DataContext).OfType<MainWindowViewModel>().Distinct())
        {
            var disposing = vm.DisposeAsync().AsTask();
            if (await Task.WhenAny(disposing, Task.Delay(CleanupTimeout)) != disposing)
            {
                if (throwOnTimeout)
                    throw new TimeoutException($"La ventana no cerró sus conexiones en {CleanupTimeout.TotalSeconds:N0} s.");
                continue;
            }
            if (throwOnTimeout) await disposing;
        }
    }
}
