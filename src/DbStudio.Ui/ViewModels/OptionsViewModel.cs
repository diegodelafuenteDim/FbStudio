using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbStudio.Core.Profiles;
using DbStudio.Ui.Resources;
using DbStudio.Workspace;

namespace DbStudio.Ui.ViewModels;

/// <summary>Una plantilla mientras se edita en Opciones.</summary>
public sealed partial class TemplateEdit : ObservableObject
{
    [ObservableProperty] private string _abbreviation = "";
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _text = "";
}

/// <summary>Copia editable de las opciones del sistema: nada cambia hasta «Aceptar».</summary>
public sealed partial class OptionsViewModel : ObservableObject
{
    /// <summary>Letras de ancho fijo conocidas; se ofrecen las que estén instaladas.</summary>
    private static readonly string[] MonospaceFonts =
        ["Cascadia Mono", "Cascadia Code", "Consolas", "JetBrains Mono", "Fira Code", "Source Code Pro", "Courier New", "Lucida Console"];

    /// <summary>Lo guardado al abrir: lo que la ventana no muestra (archivos recientes, lo que se recuerda de Datos, la última versión vista…) sigue igual.</summary>
    private readonly AppSettings _current;

    public OptionsViewModel(AppSettings current, AssistantsInfo? assistants = null)
    {
        _current = current;
        Assistants = assistants ?? AssistantsInfo.Empty;
        _folderColors = current.FolderColors; // se cambian desde el árbol: acá solo pasan
        var installed = InstalledFonts();
        Fonts = MonospaceFonts.Where(f => installed is null || installed.Contains(f))
            .Append(current.EditorFontFamily).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Load(current);
    }

    /// <summary>Las opciones como estaban al abrir la ventana (las pestañas del motor leen de acá lo suyo).</summary>
    public AppSettings Current => _current;

    public IReadOnlyList<int> RowLimits => AppSettings.RowLimits;

    /// <summary>La pestaña «Asistentes (MCP)» (D-117): solo para mirar y copiar, salvo el largo de las respuestas.</summary>
    public AssistantsInfo Assistants { get; }

    public string AssistantsDatabases => Assistants.EnabledDatabases.Count == 0
        ? Strings.AssistantsNoneEnabled
        : string.Join(", ", Assistants.EnabledDatabases);

    public string AssistantsConfig => McpSetup.Config(Assistants.Command, Assistants.Arguments);

    public IReadOnlyList<string> AssistantsCalls => Assistants.Calls.Select(McpSetup.Line).ToList();

    public bool HasAssistantsCalls => Assistants.Calls.Count > 0;

    [ObservableProperty] private decimal? _mcpResponseLimit;
    [ObservableProperty] private bool _mcpShowClients;
    public IReadOnlyList<string> Themes { get; } = [Strings.ThemeSystem, Strings.ThemeLight, Strings.ThemeDark];

    /// <summary>En el mismo orden que <see cref="UiLanguage.Codes"/>; cada idioma con su propio nombre.</summary>
    public IReadOnlyList<string> Languages { get; } = [Strings.LanguageSystem, "Español", "English"];

    [ObservableProperty] private int _languageIndex;
    public IReadOnlyList<string> Fonts { get; }

    [ObservableProperty] private int _themeIndex;

    private readonly Dictionary<string, string>? _folderColors;

    /// <summary>Colores de los entornos (F-20): los rojos solo para producción.</summary>
    public IReadOnlyList<ColorChoice> DevelopmentColors { get; } = ColorChoice.For(ProfileEnvironment.Desarrollo);
    public IReadOnlyList<ColorChoice> TestColors { get; } = ColorChoice.For(ProfileEnvironment.Prueba);
    public IReadOnlyList<ColorChoice> ProductionColors { get; } = ColorChoice.For(ProfileEnvironment.Produccion);
    [ObservableProperty] private ColorChoice? _developmentColor;
    [ObservableProperty] private ColorChoice? _testColor;
    [ObservableProperty] private ColorChoice? _productionColor;
    [ObservableProperty] private decimal? _historyRetentionDays;
    [ObservableProperty] private int _defaultRowLimit;
    [ObservableProperty] private decimal? _lockTimeoutSeconds;
    [ObservableProperty] private string _editorFontFamily = AppSettings.DefaultFont;
    [ObservableProperty] private decimal? _editorFontSize;
    [ObservableProperty] private decimal? _tabSize;
    [ObservableProperty] private bool _convertTabsToSpaces;
    [ObservableProperty] private bool _showLineNumbers;
    [ObservableProperty] private bool _highlightCurrentLine;
    [ObservableProperty] private bool _scrollPastEnd;
    [ObservableProperty] private bool _zoomWithCtrlWheel;
    [ObservableProperty] private bool _showFolding;
    [ObservableProperty] private bool _restoreTabs;
    [ObservableProperty] private bool _formatUppercaseKeywords;

    /// <summary>Plantillas del editor, editables (F-32).</summary>
    public System.Collections.ObjectModel.ObservableCollection<TemplateEdit> Templates { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedTemplate))]
    [NotifyCanExecuteChangedFor(nameof(DeleteTemplateCommand))]
    private TemplateEdit? _selectedTemplate;

    public bool HasSelectedTemplate => SelectedTemplate is not null;

    [RelayCommand]
    private void AddTemplate()
    {
        var n = 1;
        while (Templates.Any(t => t.Abbreviation == Strings.OptionsTemplateNew + n)) n++;
        var template = new TemplateEdit { Abbreviation = Strings.OptionsTemplateNew + n, Text = DbStudio.Core.Sql.SqlTemplates.Cursor };
        Templates.Add(template);
        SelectedTemplate = template;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedTemplate))]
    private void DeleteTemplate()
    {
        if (SelectedTemplate is not { } t) return;
        var index = Templates.IndexOf(t);
        Templates.Remove(t);
        SelectedTemplate = Templates.Count == 0 ? null : Templates[Math.Clamp(index, 0, Templates.Count - 1)];
    }

    [RelayCommand]
    private void DefaultTemplates() => LoadTemplates(FactoryTemplates);

    /// <summary>Las de fábrica, que da el motor de la app.</summary>
    private static IReadOnlyList<DbStudio.Core.Sql.SqlTemplate> FactoryTemplates => AppServices.Engine.Dialect.Templates;

    private void LoadTemplates(IEnumerable<DbStudio.Core.Sql.SqlTemplate> templates)
    {
        Templates.Clear();
        foreach (var t in templates) Templates.Add(new TemplateEdit { Abbreviation = t.Abbreviation, Name = t.Name, Text = t.Text });
        SelectedTemplate = Templates.FirstOrDefault();
    }

    /// <summary>Las plantillas como quedaron; null si son las de fábrica.</summary>
    private IReadOnlyList<DbStudio.Core.Sql.SqlTemplate>? TemplatesToSave()
    {
        var list = Templates.Select(t => new DbStudio.Core.Sql.SqlTemplate(t.Abbreviation.Trim(), t.Name.Trim(), t.Text)).ToList();
        return list.SequenceEqual(FactoryTemplates) ? null : list;
    }
    [ObservableProperty] private decimal? _transactionWarnMinutes;
    [ObservableProperty] private decimal? _transactionDangerMinutes;
    [ObservableProperty] private decimal? _oatWarnMinutes;
    [ObservableProperty] private decimal? _oatDangerMinutes;
    [ObservableProperty] private bool _oatIgnoreMaintenance;

    /// <summary>Pestaña Datos: true = mostrar los comandos antes de ejecutar; false = ejecutar directamente.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApplyDirectly))]
    private bool _previewDataChanges;

    public bool ApplyDirectly
    {
        get => !PreviewDataChanges;
        set => PreviewDataChanges = !value;
    }

    /// <summary>Scripts: true = parar en el primer error; false = seguir con la siguiente sentencia.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScriptContinueOnError))]
    private bool _scriptStopOnError;

    public bool ScriptContinueOnError
    {
        get => !ScriptStopOnError;
        set => ScriptStopOnError = !value;
    }

    private void Load(AppSettings s)
    {
        ThemeIndex = (int)s.Theme;
        ColorChoice Pick(IReadOnlyList<ColorChoice> choices, ProfileEnvironment environment)
        {
            var hex = s.EnvironmentColors?.GetValueOrDefault(environment) ?? ColorPalette.Default(environment);
            return choices.FirstOrDefault(c => string.Equals(c.Hex, hex, StringComparison.OrdinalIgnoreCase)) ?? choices[0];
        }
        DevelopmentColor = Pick(DevelopmentColors, ProfileEnvironment.Desarrollo);
        TestColor = Pick(TestColors, ProfileEnvironment.Prueba);
        ProductionColor = Pick(ProductionColors, ProfileEnvironment.Produccion);
        LanguageIndex = Math.Max(0, UiLanguage.Codes.ToList().IndexOf(s.Language));
        HistoryRetentionDays = s.HistoryRetentionDays;
        DefaultRowLimit = s.DefaultRowLimit;
        LockTimeoutSeconds = s.LockTimeoutSeconds;
        EditorFontFamily = s.EditorFontFamily;
        EditorFontSize = (decimal)s.EditorFontSize;
        TabSize = s.TabSize;
        ConvertTabsToSpaces = s.ConvertTabsToSpaces;
        ShowLineNumbers = s.ShowLineNumbers;
        HighlightCurrentLine = s.HighlightCurrentLine;
        ScrollPastEnd = s.ScrollPastEnd;
        ZoomWithCtrlWheel = s.ZoomWithCtrlWheel;
        ShowFolding = s.ShowFolding;
        RestoreTabs = s.RestoreTabs;
        FormatUppercaseKeywords = s.FormatUppercaseKeywords;
        LoadTemplates(s.EffectiveTemplates(FactoryTemplates));
        PreviewDataChanges = s.PreviewDataChanges;
        ScriptStopOnError = s.ScriptStopOnError;
        TransactionWarnMinutes = s.TransactionWarnMinutes;
        TransactionDangerMinutes = s.TransactionDangerMinutes;
        OatWarnMinutes = s.OatWarnMinutes;
        OatDangerMinutes = s.OatDangerMinutes;
        OatIgnoreMaintenance = s.OatIgnoreMaintenance;
        McpResponseLimit = s.McpResponseLimit;
        McpShowClients = s.McpShowClients;
    }

    /// <summary>Un campo numérico vacío vuelve a su valor por defecto.</summary>
    public AppSettings ToSettings()
    {
        var d = new AppSettings();
        return (_current with
        {
            Theme = (AppTheme)Math.Clamp(ThemeIndex, 0, Themes.Count - 1),
            EnvironmentColors = new Dictionary<ProfileEnvironment, string>
            {
                [ProfileEnvironment.Desarrollo] = DevelopmentColor?.Hex ?? ColorPalette.Default(ProfileEnvironment.Desarrollo),
                [ProfileEnvironment.Prueba] = TestColor?.Hex ?? ColorPalette.Default(ProfileEnvironment.Prueba),
                [ProfileEnvironment.Produccion] = ProductionColor?.Hex ?? ColorPalette.Default(ProfileEnvironment.Produccion),
            },
            FolderColors = _folderColors,
            Language = UiLanguage.Codes[Math.Clamp(LanguageIndex, 0, UiLanguage.Codes.Count - 1)],
            HistoryRetentionDays = (int?)HistoryRetentionDays ?? d.HistoryRetentionDays,
            DefaultRowLimit = DefaultRowLimit,
            LockTimeoutSeconds = (int?)LockTimeoutSeconds ?? d.LockTimeoutSeconds,
            EditorFontFamily = EditorFontFamily,
            EditorFontSize = (double?)EditorFontSize ?? d.EditorFontSize,
            TabSize = (int?)TabSize ?? d.TabSize,
            ConvertTabsToSpaces = ConvertTabsToSpaces,
            ShowLineNumbers = ShowLineNumbers,
            HighlightCurrentLine = HighlightCurrentLine,
            ScrollPastEnd = ScrollPastEnd,
            ZoomWithCtrlWheel = ZoomWithCtrlWheel,
            ShowFolding = ShowFolding,
            RestoreTabs = RestoreTabs,
            FormatUppercaseKeywords = FormatUppercaseKeywords,
            Templates = TemplatesToSave(),
            PreviewDataChanges = PreviewDataChanges,
            ScriptStopOnError = ScriptStopOnError,
            TransactionWarnMinutes = (int?)TransactionWarnMinutes ?? d.TransactionWarnMinutes,
            TransactionDangerMinutes = (int?)TransactionDangerMinutes ?? d.TransactionDangerMinutes,
            OatWarnMinutes = (int?)OatWarnMinutes ?? d.OatWarnMinutes,
            OatDangerMinutes = (int?)OatDangerMinutes ?? d.OatDangerMinutes,
            OatIgnoreMaintenance = OatIgnoreMaintenance,
            McpResponseLimit = (int?)McpResponseLimit ?? d.McpResponseLimit,
            McpShowClients = McpShowClients,
        }).Normalized();
    }

    [RelayCommand]
    private void ResetDefaults() => Load(new AppSettings());

    private static HashSet<string>? InstalledFonts()
    {
        try
        {
            return FontManager.Current.SystemFonts.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return null; // sin poder listar las fuentes (p. ej. en pruebas sin ventana), se ofrecen todas
        }
    }
}
