using Avalonia.Controls;
using DbStudio.Core.Engine;
using DbStudio.Ui.ViewModels;
using DbStudio.Workspace;

namespace DbStudio.Ui.Views;

/// <summary>Opciones del sistema. Devuelve las opciones nuevas con «Aceptar», o null.</summary>
public partial class OptionsWindow : Window
{
    public OptionsWindow() : this(new OptionsViewModel(new AppSettings())) { }

    public OptionsWindow(OptionsViewModel options)
    {
        InitializeComponent();
        // Las pestañas de lo que el motor no tiene no se muestran: el conector MCP y el monitoreo.
        foreach (var section in Sections.Items.OfType<TabItem>())
        {
            if (Equals(section.Header, DbStudio.Ui.Resources.Strings.OptionsAssistants)) section.IsVisible = AppServices.Has(EngineFeatures.Assistants);
            else if (Equals(section.Header, DbStudio.Ui.Resources.Strings.OptionsMonitor)) section.IsVisible = AppServices.Has(EngineFeatures.Monitoring);
        }
        // Las pestañas propias del motor, después de las comunes: cada una agrega lo suyo a las opciones al aceptar.
        var enginePages = AppServices.Screens.OptionsPages(options.Current);
        foreach (var page in enginePages) Sections.Items.Add(new TabItem { Header = page.Header, Content = page.Content });
        DataContext = options;
        CanMinimize = false;
        ShowInTaskbar = false;
        OkButton.Click += (_, _) => Close(enginePages.Aggregate(options.ToSettings(), (settings, page) => page.Apply(settings)));
        CancelButton.Click += (_, _) => Close(null);
        CopyAssistantsConfigButton.Click += async (_, _) =>
        {
            if (GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, options.AssistantsConfig);
            AssistantsCopied.Text = DbStudio.Ui.Resources.Strings.AssistantsCopied;
        };
    }

    public OptionsViewModel Options => (OptionsViewModel)DataContext!;
}
