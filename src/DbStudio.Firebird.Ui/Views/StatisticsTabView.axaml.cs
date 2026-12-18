using Avalonia.Controls;
using Avalonia.Input.Platform;
using DbStudio.Firebird.Ui.Resources;
using DbStudio.Firebird.Ui.ViewModels;
using DbStudio.Ui.ViewModels;

namespace DbStudio.Firebird.Ui.Views;

/// <summary>
/// Pestaña de estadísticas: tarjetas con lo importante, todos los datos del encabezado, las tablas e índices, la
/// comparación con otra base y el texto de gstat.
/// </summary>
public partial class StatisticsTabView : UserControl
{
    public StatisticsTabView()
    {
        InitializeComponent();
        CopyButton.Click += async (_, _) =>
        {
            if (DataContext is not StatisticsTabViewModel stats || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            await clipboard.SetTextAsync(stats.Document.Text);
            stats.Status = FirebirdStrings.StatsCopied;
        };
        // Las tablas de la base se leen la primera vez que se abre la lista.
        TablesButton.Flyout!.Opened += (_, _) => _ = (DataContext as StatisticsTabViewModel)?.LoadTablesAsync();
        // Elegir un área tilda sus tablas; la lista vuelve a quedar vacía para elegir otra.
        AreaPicker.SelectionChanged += async (_, _) =>
        {
            if (AreaPicker.SelectedItem is not string area || DataContext is not StatisticsTabViewModel stats) return;
            AreaPicker.SelectedItem = null;
            await stats.ChooseAreaAsync(area);
        };
    }

    public DbStudio.Ui.ResultGrid.DrawnGrid Tables => TablesGrid;
    public DbStudio.Ui.ResultGrid.DrawnGrid Indexes => IndexesGrid;
    public DbStudio.Ui.ResultGrid.DrawnGrid CompareTables => CompareTablesGrid;
    public DbStudio.Ui.ResultGrid.DrawnGrid CompareIndexes => CompareIndexesGrid;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not StatisticsTabViewModel stats) return;
        OutputView.Document = stats.Document;
        stats.AnalysisChanged += (tableColumns, tableRows, indexColumns, indexRows) =>
        {
            TablesGrid.SetData(tableColumns, tableRows);
            IndexesGrid.SetData(indexColumns, indexRows);
        };
        stats.ComparisonChanged += (tableColumns, tableRows, indexColumns, indexRows) =>
        {
            CompareTablesGrid.SetData(tableColumns, tableRows);
            CompareIndexesGrid.SetData(indexColumns, indexRows);
        };
    }
}
