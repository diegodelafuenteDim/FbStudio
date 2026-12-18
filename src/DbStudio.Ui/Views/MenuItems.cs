using Avalonia.Controls;

namespace DbStudio.Ui.Views;

/// <summary>Las entradas de los menús que se arman en código (el del árbol): un texto y lo que hace al elegirla.</summary>
public static class MenuItems
{
    public static MenuItem Item(string header, Func<Task> action, bool enabled = true)
    {
        var mi = new MenuItem { Header = header, IsEnabled = enabled };
        mi.Click += async (_, _) => await action();
        return mi;
    }

    /// <summary>Un submenú con sus entradas.</summary>
    public static MenuItem Group(string header, params Control[] children) => new() { Header = header, ItemsSource = children };

    /// <summary>Una acción que termina enseguida, como las que piden las entradas.</summary>
    public static Func<Task> Run(Action action) => () =>
    {
        action();
        return Task.CompletedTask;
    };
}
