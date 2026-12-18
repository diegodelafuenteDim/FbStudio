using System.Diagnostics;
using DbStudio.Ui.Resources;
using System.Text;
using System.Threading.Channels;
using Avalonia.Collections;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbStudio.Core.Export;
using DbStudio.Core.Metadata;
using DbStudio.Core.Profiles;
using DbStudio.Core.Results;
using DbStudio.Core.Sql;
using Material.Icons;
using DbStudio.Core.Engine;

namespace DbStudio.Ui.ViewModels;

/// <summary>Qué parte del editor ejecuta F9 / Ctrl+Enter.</summary>
public enum ExecutionScope
{
    /// <summary>Todo el editor (F9 sin selección).</summary>
    All,
    /// <summary>La selección (F9 con selección).</summary>
    Selection,
    /// <summary>La sentencia donde está el cursor (Ctrl+Enter).</summary>
    Statement,
}

public enum EditorTabKind
{
    Sql,
    Object,
    Search,
    Monitor,
    Statistics,
    Script,
    Compare,
    Maintenance,
    Trace,
    Import,
    Security,
    Areas,
    Diagram,
    TestData,
    DataCompare,
}

/// <summary>
/// Una pestaña de editor: su base, su sesión (conexión + transacción propias, D-04), su texto y sus resultados.
/// Las pestañas de objeto (procedimiento, vista, tabla…) muestran el DDL y, si es PSQL, permiten compilarlo.
/// </summary>
public partial class EditorTabViewModel : ObservableObject, IAsyncDisposable
{
    public const int MessagesTab = 4; // Resultados, Plan, Estadísticas, Historial, Mensajes, Dependencias
    public const int DependenciesTab = 5;
    public const int PlanTab = 1;
    public const int DataTab = 6;
    private const int UiChunkRows = 5_000;

    private readonly MainWindowViewModel _owner;
    private IQuerySession? _session;
    private CancellationTokenSource? _cts;

    // Mientras se espera la primera fila: cuánto lleva y si el plan avisa una lectura completa.
    private readonly Stopwatch _runClock = new();
    private string? _runKeyword;
    private string? _planWarning;
    private Avalonia.Threading.DispatcherTimer? _waitTimer;

    // Último resultado con filas: para exportarlo (o re-ejecutarlo completo).
    private string? _lastSql;
    private IReadOnlyList<object?>? _lastParameters;
    private StatementInfo? _lastStatement;
    private ColumnInfo[] _lastColumns = [];

    // Texto tal como se leyó (o se compiló) por última vez: para avisar de cambios sin compilar.
    private string _savedText;

    public EditorTabViewModel(MainWindowViewModel owner, ConnectionProfile? profile, string baseTitle, string text = "")
    {
        _owner = owner;
        _profile = profile;
        _baseTitle = baseTitle;
        Document = new TextDocument(text);
        _savedText = text;
        Document.TextChanged += (_, _) => { if (Kind == EditorTabKind.Object || FilePath is not null) IsModified = Document.Text != _savedText; };
    }

    /// <summary>El archivo .sql de la consulta (Consulta → «Abrir archivo» o «Guardar como»); null si nunca se guardó.</summary>
    [ObservableProperty] private string? _filePath;

    private System.Text.Encoding _fileEncoding = new System.Text.UTF8Encoding(false);

    /// <summary>
    /// Lee un archivo .sql en la pestaña (UTF-8 o Windows-1252, como venga): el texto, su nombre como título y, desde
    /// acá, el aviso de cambios sin guardar.
    /// </summary>
    public void LoadFile(string path)
    {
        var encoding = Core.Import.ImportFile.DetectEncoding(path);
        var text = File.ReadAllText(path, encoding);
        _fileEncoding = encoding;
        FilePath = path;
        Document.Text = text;
        BaseTitle = Path.GetFileName(path);
        MarkSaved();
        Status = string.Format(Strings.FileOpened, path);
    }

    /// <summary>
    /// Guarda el texto en un archivo, con la codificación con que se leyó (uno nuevo, UTF-8). En la pestaña de un objeto
    /// es una copia: sus «cambios sin compilar» siguen siendo respecto de la base.
    /// </summary>
    public void SaveFile(string path)
    {
        var encoding = _fileEncoding;
        var note = "";
        if (encoding.CodePage == 1252)
        {
            // Una letra que Windows-1252 no tiene se perdería: entonces va en UTF-8.
            try { System.Text.Encoding.GetEncoding(1252, System.Text.EncoderFallback.ExceptionFallback, System.Text.DecoderFallback.ExceptionFallback).GetByteCount(Document.Text); }
            catch (System.Text.EncoderFallbackException)
            {
                encoding = new System.Text.UTF8Encoding(false);
                note = " " + Strings.FileSavedAsUtf8;
            }
        }
        File.WriteAllText(path, Document.Text, encoding);
        Status = string.Format(Strings.FileSaved, path) + note;
        if (Kind == EditorTabKind.Object) return;
        _fileEncoding = encoding;
        FilePath = path;
        BaseTitle = Path.GetFileName(path);
        MarkSaved();
    }

    /// <summary>Hay cambios sin guardar en el archivo (no en la base, como en la pestaña de un objeto).</summary>
    public bool HasUnsavedFile => Kind == EditorTabKind.Sql && FilePath is not null && IsModified;

    public EditorTabKind Kind { get; init; } = EditorTabKind.Sql;

    /// <summary>Objeto que muestra una pestaña de objeto (null en pestañas de consulta).</summary>
    public DbObject? Object { get; init; }

    public bool IsObjectTab => Kind == EditorTabKind.Object;

    /// <summary>Tablas y vistas tienen la pestaña «Datos» (F-3).</summary>
    public bool HasDataTab => Kind == EditorTabKind.Object && Object is { } o && DbObjectKinds.IsRelation(o.Kind);

    private TableDataViewModel? _data;

    /// <summary>Datos de la tabla o vista (se leen recién al elegir la pestaña).</summary>
    public TableDataViewModel? Data => HasDataTab ? _data ??= new TableDataViewModel(this) : null;

    /// <summary>Procedimientos, triggers, vistas y funciones se pueden editar y compilar desde su pestaña.</summary>
    public bool IsCompilable => Kind == EditorTabKind.Object && Object is { } o && DbObjectKinds.IsCompilable(o.Kind);

    /// <summary>
    /// La pestaña de una tabla (o de otro objeto que no se compila): el DDL es para ver o copiar y no se ejecuta nada desde
    /// acá. Correrlo como script intentaría crear de nuevo la tabla, sus claves, índices, triggers y permisos.
    /// </summary>
    public bool IsReadOnlyObject => Kind == EditorTabKind.Object && !IsCompilable;

    /// <summary>Si es la pestaña de un objeto de solo lectura, lo avisa y devuelve true: no se ejecuta.</summary>
    private bool RefuseReadOnlyObject()
    {
        if (!IsReadOnlyObject) return false;
        Status = string.Format(Strings.ObjectTabReadOnly, BaseTitle);
        return true;
    }

    public string ObjectCaption => Object is { } o ? $"{DbObjectKinds.Singular(o.Kind)} {o.DisplayName}" + (o.Detail is { } d ? $" · {d}" : "") : "";

    private string _baseTitle;

    /// <summary>Una consulta sin archivo se puede renombrar («Consulta 3» → «Turnos del día»); se recuerda al cerrar.</summary>
    public bool CanRename => Kind == EditorTabKind.Sql && this is not SearchTabViewModel && FilePath is null;

    public void Rename(string title)
    {
        if (CanRename && title.Trim() is { Length: > 0 } trimmed) BaseTitle = trimmed;
    }

    public string BaseTitle
    {
        get => _baseTitle;
        protected set
        {
            _baseTitle = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(TitleText));
        }
    }

    public TextDocument Document { get; }
    public MainWindowViewModel Owner => _owner;
    /// <summary>El ícono de la pestaña: el del objeto o, en una consulta, una hoja; sin base, una base tachada (D-123).</summary>
    public virtual MaterialIconKind Icon => Object is { } o ? DatabaseTreeViewModel.IconFor(o.Kind)
        : Kind == EditorTabKind.Sql && Profile is null ? MaterialIconKind.DatabaseOffOutline
        : MaterialIconKind.FileDocumentEditOutline;
    public AvaloniaList<object[]> Rows { get; } = [];
    /// <summary>
    /// Catálogo de la base para autocompletar: compartido entre pestañas y cargado en segundo plano la primera vez
    /// que se pide (mientras tanto, vacío).
    /// </summary>
    public MetadataCatalog Catalog => Profile is { } p ? _owner.CatalogFor(p) : MetadataCatalog.Empty;

    /// <summary>
    /// Ctrl+clic o F12 (F-32): abre el objeto cuyo nombre está en <paramref name="offset"/>. Un alias («t» o «t.ID»)
    /// lleva a su tabla; una columna sin alias, a la tabla del FROM que la tiene; lo demás se busca por nombre en la base
    /// (tabla, vista, procedimiento, función, paquete, generador, excepción, trigger, índice, dominio o rol).
    /// </summary>
    public async Task<bool> GoToDefinitionAsync(string text, int offset)
    {
        if (Profile is not { } profile)
        {
            Status = Strings.NoDatabase;
            return false;
        }
        if (SqlNavigation.NameAt(Dialect, text, offset) is not { } name)
        {
            Status = Strings.GoToNoName;
            return false;
        }
        // Un alias lleva a su tabla; con schemas, «schema.tabla» es la tabla antes que el schema.
        var targets = SqlNavigation.Targets(Dialect, text, offset, name);
        var target = targets[0];
        try
        {
            Status = string.Format(Strings.GoToOpening, target);
            DbObject? obj = null;
            foreach (var candidate in targets)
                if ((obj = await _owner.WithExplorerAsync(profile, e => e.FindObjectAsync(candidate))) is not null) break;
            if (obj is null && name.Qualifier is null)
            {
                var statement = SqlScriptSplitter.AtCaret(Dialect, text, offset)?.Text ?? text;
                var catalog = Catalog;
                if (SqlCompletion.TablesInText(Dialect, statement).FirstOrDefault(t => catalog.Columns.TryGetValue(t, out var columns)
                        && columns.Contains(name.Name, StringComparer.OrdinalIgnoreCase)) is { } table)
                    obj = await _owner.WithExplorerAsync(profile, e => e.FindObjectAsync(table.ToUpperInvariant()));
            }
            if (obj is null)
            {
                Status = string.Format(Strings.GoToNotFound, target, profile.Name);
                return false;
            }
            Status = Strings.Ready;
            await _owner.OpenObjectAsync(profile, obj);
            return true;
        }
        catch (Exception ex)
        {
            Status = string.Format(Strings.ErrorStatus, ex.Message.Split('\n', 2)[0].Trim());
            return false;
        }
    }

    /// <summary>La vista reconstruye las columnas de la grilla cuando llega un resultado con filas.</summary>
    public event Action<ColumnInfo[]>? ColumnsChanged;

    /// <summary>La vista mueve el cursor a una línea (errores de compilación con "line N, column M").</summary>
    public event Action<int, int>? GoToRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(TitleText), nameof(EnvironmentTone), nameof(IsSuccessTone), nameof(IsWarningTone), nameof(IsDangerTone),
        nameof(IsDevTone), nameof(IsTestTone), nameof(IsProdTone), nameof(CompileHint), nameof(CanChooseTransactionMode), nameof(TransactionModeTip),
        nameof(Icon), nameof(ProfileTip), nameof(CanPickDatabase), nameof(PickDatabaseTip), nameof(DataWherePlaceholder))]
    [NotifyCanExecuteChangedFor(nameof(CompileCommand))]
    private ConnectionProfile? _profile;

    /// <summary>
    /// La base que tenía la consulta antes de quedar sin base (se desconectó o se borró su registro, D-123); null si nunca
    /// tuvo o si ya se eligió otra. Se muestra en la franja y en la pestaña: «Sin base (antes: Base de pruebas)».
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProfileTip))]
    private string? _previousProfileName;

    /// <summary>El tooltip de la pestaña: la base y dónde está o, sin base, de cuál quedó (D-123).</summary>
    public string ProfileTip => Profile?.Display
        ?? (PreviousProfileName is { } previous ? string.Format(Strings.NoDatabaseBefore, previous) : Strings.NoDatabase);

    /// <summary>
    /// La base de la consulta se puede cambiar desde la franja (D-123): solo en una consulta (no en la pestaña de un objeto
    /// o de una herramienta) y sin transacción abierta ni algo ejecutándose, la misma regla que el doble clic del árbol.
    /// </summary>
    public bool CanPickDatabase => Kind == EditorTabKind.Sql && CanChangeProfile;

    /// <summary>Por qué se puede o no cambiar la base desde la franja.</summary>
    public string PickDatabaseTip => Kind != EditorTabKind.Sql ? Strings.PickDatabaseFixedTip
        : IsRunning ? Strings.PickDatabaseRunningTip
        : InTransaction ? Strings.PickDatabaseTransactionTip
        : Strings.PickDatabaseTip;

    /// <summary>
    /// La base de donde salieron los resultados, el plan y las estadísticas que se ven: si la consulta pasa a otra, se borran
    /// para no leerlos como si fueran de la nueva (D-123). Al quedar sin base se conservan.
    /// </summary>
    private Guid? _resultsProfileId;

    [ObservableProperty] private bool _isSelected;

    /// <summary>Comentario del objeto (COMMENT ON).</summary>
    [ObservableProperty] private string? _description;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(TitleText))]
    private bool _isModified;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesHeader), nameof(UsesItems))]
    private IReadOnlyList<DependencyRow> _uses = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsedByHeader), nameof(UsedByItems))]
    private IReadOnlyList<DependencyRow> _usedBy = [];

    /// <summary>Filtra las dos listas de dependencias por nombre o detalle (columnas, FK).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesItems), nameof(UsedByItems), nameof(UsesHeader), nameof(UsedByHeader))]
    private string _dependencyFilter = "";

    /// <summary>Lo que usa el objeto, agrupado por tipo («Tablas (11)») y filtrado.</summary>
    public IReadOnlyList<DependencyListItem> UsesItems => DependencyListItem.Build(Uses, DependencyFilter);

    /// <summary>Quién usa al objeto, agrupado por tipo («Procedimientos (167)») y filtrado.</summary>
    public IReadOnlyList<DependencyListItem> UsedByItems => DependencyListItem.Build(UsedBy, DependencyFilter);

    [ObservableProperty] private string _dependenciesStatus = "";

    public string UsesHeader => Header(Strings.DependenciesUses, Uses);
    public string UsedByHeader => Header(Strings.DependenciesUsedBy, UsedBy);

    private string Header(string label, IReadOnlyList<DependencyRow> rows) =>
        DependencyFilter.Trim().Length == 0
            ? $"{label} ({rows.Count})"
            : $"{label} ({string.Format(Strings.TreeFilterCount, rows.Count(r => DependencyListItem.Matches(r, DependencyFilter)), rows.Count)})";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand), nameof(CommitCommand), nameof(RollbackCommand), nameof(CompileCommand))]
    [NotifyPropertyChangedFor(nameof(CanChangeProfile), nameof(CanChooseTransactionMode), nameof(CanPickDatabase), nameof(PickDatabaseTip))]
    private bool _isRunning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitCommand), nameof(RollbackCommand))]
    [NotifyPropertyChangedFor(nameof(CanChangeProfile), nameof(TransactionText), nameof(Title), nameof(IsTransactionOld), nameof(IsTransactionVeryOld),
        nameof(CanChooseTransactionMode), nameof(TransactionModeTip), nameof(CanPickDatabase), nameof(PickDatabaseTip))]
    private bool _inTransaction;

    /// <summary>
    /// Con una transacción de escritura abierta, cada 30 s se vuelve a mirar hace cuánto: pasa a ámbar y a rojo según
    /// Opciones, y al pasar a rojo se avisa una vez (una olvidada traba la OAT del servidor para todos).
    /// </summary>
    partial void OnInTransactionChanged(bool value)
    {
        _warnedOldTransaction = false;
        if (value)
        {
            _transactionTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => RefreshTransactionAge());
            _transactionTimer.Start();
        }
        else _transactionTimer?.Stop();
    }

    private DispatcherTimer? _transactionTimer;
    private bool _warnedOldTransaction;

    /// <summary>La hora (UTC) para medir la transacción; las pruebas la adelantan.</summary>
    internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    /// <summary>Hace cuánto está abierta la transacción de escritura (null si no hay).</summary>
    public TimeSpan? TransactionAge => InTransaction && _session?.TransactionStartedAt is { } started ? Clock() - started : null;

    public bool IsTransactionOld => TransactionAge is { } age && age.TotalMinutes >= _owner.Options.TransactionWarnMinutes && !IsTransactionVeryOld;
    public bool IsTransactionVeryOld => TransactionAge is { } age && age.TotalMinutes >= _owner.Options.TransactionDangerMinutes;

    /// <summary>Vuelve a calcular hace cuánto está abierta (lo llama el temporizador) y avisa una vez al pasar a rojo.</summary>
    public void RefreshTransactionAge()
    {
        OnPropertyChanged(nameof(TransactionText));
        OnPropertyChanged(nameof(IsTransactionOld));
        OnPropertyChanged(nameof(IsTransactionVeryOld));
        if (IsTransactionVeryOld && !_warnedOldTransaction && TransactionAge is { } age)
        {
            _warnedOldTransaction = true;
            _owner.Notify(string.Format(Strings.TransactionVeryOldNotice, BaseTitle, AgeText(age)));
        }
    }

    /// <summary>«menos de 1 min», «12 min», «1 h 05 min».</summary>
    internal static string AgeText(TimeSpan age) =>
        age.TotalMinutes < 1 ? Strings.AgeUnderAMinute
        : age.TotalHours < 1 ? string.Format(Strings.AgeMinutes, (int)age.TotalMinutes)
        : string.Format(Strings.AgeHoursMinutes, (int)age.TotalHours, age.Minutes);

    [ObservableProperty] private string _status = Strings.Ready;

    /// <summary>La última ejecución no llegó a dar un resultado (error de conexión, por ejemplo).</summary>
    private bool _lastRunThrew;
    [ObservableProperty] private string _plan = "";
    [ObservableProperty] private string _stats = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessages))]
    private string _messages = "";

    /// <summary>Hay mensajes: la pestaña Mensajes ofrece guardarlos o copiarlos.</summary>
    public bool HasMessages => Messages.Length > 0;

    /// <summary>
    /// Lo que se guarda con «Guardar registro…»: cuándo, en qué base (sin la contraseña) y los mensajes, con saltos de
    /// línea de Windows.
    /// </summary>
    public string LogForFile(DateTime now)
    {
        var header = new List<string> { string.Format(Strings.LogFileHeader, now) };
        if (Profile is { } p) header.Add(string.Format(Strings.LogFileDatabase, p.Name, p.User, p.Host, p.Port, p.Database));
        var text = string.Join("\n", header) + "\n\n" + Messages;
        return text.Replace("\r\n", "\n").Replace("\n", "\r\n");
    }
    [ObservableProperty] private int _selectedResultTab;

    partial void OnSelectedResultTabChanged(int value)
    {
        if (value == DataTab && Data is { } data) _ = data.EnsureLoadedAsync();
    }
    [ObservableProperty] private bool _canExportFull;

    public string Title => (InTransaction ? "● " : "") + TitleText;

    /// <summary>El título sin el ● (en la pestaña, el ● va aparte y en rojo).</summary>
    public string TitleText => BaseTitle + (IsModified ? " *" : "") + (Profile is { } p ? $" · {p.Name}" : "");

    /// <summary>Color del entorno para el borde de la pestaña (verde, naranja, rojo; gris sin base).</summary>
    public Tone EnvironmentTone => Tones.ForEnvironment(Profile?.Environment);
    public bool IsSuccessTone => EnvironmentTone == Tone.Success;
    public bool IsWarningTone => EnvironmentTone == Tone.Warning;
    public bool IsDangerTone => EnvironmentTone == Tone.Danger;
    public bool IsDevTone => EnvironmentTone == Tone.Development;
    public bool IsTestTone => EnvironmentTone == Tone.Test;
    public bool IsProdTone => EnvironmentTone == Tone.Production;

    public bool CanChangeProfile => !IsRunning && !InTransaction;
    public string TransactionText => !InTransaction ? ""
        : TransactionAge is { } age ? string.Format(Strings.TransactionOpenBannerAge, AgeText(age))
        : Strings.TransactionOpenBanner;

    /// <summary>Último texto de la consulta (para exportar todo o un script INSERT).</summary>
    public string? LastSql => _lastSql;

    /// <summary>
    /// Filas elegidas en la grilla como INSERT o UPDATE, para el portapapeles. En la pestaña Datos la tabla, su clave y
    /// sus columnas calculadas son las de la pestaña. En Resultados se toma la tabla del FROM de la última consulta y se
    /// leen de los metadatos su clave y sus columnas: las del resultado que no son de la tabla (expresiones, alias) o que
    /// son calculadas no se escriben. Devuelve el texto (null si no se pudo) y el mensaje para la barra de estado.
    /// </summary>
    public async Task<(string? Text, string Message)> RowScriptAsync(IReadOnlyList<ColumnInfo> columns, IReadOnlyList<object?[]> rows, bool update, bool fromData)
    {
        if (rows.Count == 0) return (null, Strings.RowScriptNoRows);
        var (target, problem) = fromData ? DataScriptTarget() : await QueryScriptTargetAsync(columns);
        if (target is null) return (null, problem ?? Strings.RowScriptNoTable);
        if (update)
        {
            if (target.KeyColumns is not { Count: > 0 } keys) return (null, problem ?? string.Format(Strings.RowScriptNoKey, RowScript.QuoteTable(Dialect, target.Table)));
            var missing = keys.Where(k => columns.All(c => c.Name != k)).ToList();
            if (missing.Count > 0) return (null, string.Format(Strings.RowScriptKeyMissing, RowScript.QuoteTable(Dialect, target.Table), string.Join(", ", missing)));
            if (columns.All(c => keys.Contains(c.Name) || target.SkipColumns.Contains(c.Name))) return (null, Strings.RowScriptNothingToSet);
        }
        if (columns.All(c => target.SkipColumns.Contains(c.Name))) return (null, string.Format(Strings.RowScriptNoColumns, RowScript.QuoteTable(Dialect, target.Table)));
        var text = update ? RowScript.Update(Dialect, target, columns, rows) : RowScript.Insert(Dialect, target, columns, rows);
        var skipped = columns.Select(c => c.Name).Where(target.SkipColumns.Contains).Distinct().ToList();
        var message = string.Format(Strings.RowScriptCopied, rows.Count, update ? "UPDATE" : "INSERT", RowScript.QuoteTable(Dialect, target.Table))
                      + (skipped.Count > 0 ? " " + string.Format(Strings.RowScriptSkipped, string.Join(", ", skipped)) : "")
                      + (target.TableGuessed ? " " + string.Format(Strings.RowScriptGuessedTable, target.Table) : "");
        return (text, message);
    }

    private (RowScriptTarget? Target, string? Problem) DataScriptTarget()
    {
        if (Data is not { IsLoaded: true } data) return (null, Strings.RowScriptNoTable);
        var keys = data.KeyColumnNames;
        var target = new RowScriptTarget(data.SqlTable, keys.Count > 0 ? keys : null, data.ComputedColumnNames);
        return (target, keys.Count == 0 ? string.Format(Strings.RowScriptNoKey, data.SqlTable) : null);
    }

    private async Task<(RowScriptTarget? Target, string? Problem)> QueryScriptTargetAsync(IReadOnlyList<ColumnInfo> columns)
    {
        var written = StatementClassifier.MainTable(Dialect, _lastSql);
        if (written is null || Profile is not { } profile)
            return (new RowScriptTarget(GuessedTable, null, new HashSet<string>(), TableGuessed: true), Strings.RowScriptNoTable);
        // Con schemas, el nombre va como se escribe en SQL («auditoria.cambios», «"Mi Tabla"»): así lo buscan los
        // metadatos (DbObject.Key) y así queda en el INSERT. Sin schemas, como lo guarda el motor.
        var name = Dialect.HasSchemas ? written
            : written.StartsWith('"') ? written.Trim('"').Replace("\"\"", "\"") : Dialect.StoredName(written);
        IReadOnlyList<DbColumn> tableColumns;
        try
        {
            tableColumns = await _owner.WithExplorerAsync(profile, e => e.LoadColumnsAsync(name));
        }
        catch (Exception)
        {
            tableColumns = []; // sin metadatos: el INSERT va con todas las columnas
        }
        if (tableColumns.Count == 0) return (new RowScriptTarget(written, null, new HashSet<string>()), Strings.RowScriptNoTable);
        var writable = tableColumns.Where(c => !c.IsComputed).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var skip = columns.Select(c => c.Name).Where(n => !writable.Contains(n)).ToHashSet(StringComparer.Ordinal);
        var keys = tableColumns.Where(c => c.IsPrimaryKey).Select(c => c.Name).ToList();
        var quoted = Dialect.HasSchemas ? written : Dialect.Quote(name);
        return (new RowScriptTarget(quoted, keys.Count > 0 ? keys : null, skip), keys.Count == 0 ? string.Format(Strings.RowScriptNoKey, quoted) : null);
    }
    public ColumnInfo[] LastColumns => _lastColumns;

    /// <summary>El SQL del motor de la base de la pestaña (sin base, el del motor de la app).</summary>
    public ISqlDialect Dialect => AppServices.DialectFor(Profile);

    /// <summary>El ejemplo gris del WHERE adicional de la pestaña Datos, con los nombres como los guarda el motor.</summary>
    public string DataWherePlaceholder => string.Format(Strings.DataWherePlaceholder, SqlExample.WithStoredNames(Dialect, Strings.DataWhereExample));

    /// <summary>La tabla que se propone cuando no se reconoce la del FROM («TABLA»), como la guarda el motor.</summary>
    public string GuessedTable => SqlExample.WithStoredNames(Dialect, Strings.ExportInsertDefaultTable);

    async partial void OnProfileChanged(ConnectionProfile? value)
    {
        if (value is { IsProduction: true } or { ReadOnly: true })
        {
            AutoCommit = false;
            IsolationIndex = 0;
        }
        if (value is not null)
        {
            PreviousProfileName = null;
            if (_resultsProfileId is { } from && from != value.Id) ClearResults();
        }
        CanExportFull = false;
        if (_session is not null)
        {
            var old = _session;
            _session = null;
            await old.DisposeAsync();
        }
    }

    /// <summary>Borra los resultados, el plan y las estadísticas (son de otra base); los mensajes quedan, como registro.</summary>
    private void ClearResults()
    {
        _resultsProfileId = null;
        Rows.Clear();
        _lastSql = null;
        _lastParameters = null;
        _lastStatement = null;
        _lastColumns = [];
        _planWarning = null;
        ColumnsChanged?.Invoke([]);
        Plan = "";
        Stats = "";
    }

    /// <summary>Lo que se ve en Resultados, Plan o Estadísticas salió de otra base (al pasar a esta se borra).</summary>
    internal bool HasResultsFromAnotherDatabase(Guid profileId) =>
        _resultsProfileId is { } from && from != profileId && (Rows.Count > 0 || Plan.Length > 0 || Stats.Length > 0);

    /// <summary>Suma un renglón al final de Mensajes, separado de lo que había.</summary>
    internal void AppendMessage(string line) => Messages = Messages.Length == 0 ? line : Messages.TrimEnd() + Environment.NewLine + Environment.NewLine + line;

    /// <summary>
    /// Se desconectó la base (o se borró su registro): la consulta queda abierta, sin base y con su texto (D-123). Lo que
    /// no se confirmó se deshace (rollback) al cerrar la conexión de la pestaña; los resultados quedan a la vista.
    /// </summary>
    internal async Task DetachAsync(DateTime now)
    {
        if (Profile is not { } profile) return;
        var hadTransaction = InTransaction;
        if (_session is { } session)
        {
            _session = null;
            await session.DisposeAsync(); // con transacción abierta: rollback
        }
        InTransaction = false;
        PreviousProfileName = profile.Name; // antes de sacar la base: la franja ya la nombra al enterarse
        Profile = null;
        AppendMessage(string.Format(hadTransaction ? Strings.TabDetachedRolledBack : Strings.TabDetached, profile.Name, now));
        Status = string.Format(Strings.TabLeftWithoutDatabase, profile.Name);
    }

    /// <summary>
    /// Lo que la red de seguridad necesita además de la sentencia: en producción, un SELECT que va a correr dentro de una
    /// transacción de escritura abierta, con los procedimientos y funciones que usa (D-73). En los demás casos no se lee el SQL.
    /// </summary>
    private SafetyContext Context(ConnectionProfile profile, StatementInfo statement, string sql, bool writeTransactionOpen) =>
        profile.IsProduction && writeTransactionOpen && statement.Kind == StatementKind.Select
            ? new SafetyContext(true, SqlRoutines.Used(Dialect, sql, Catalog))
            : SafetyContext.None;

    /// <summary>Ejecuta una sentencia. Devuelve null si no llegó al servidor (bloqueada, sin confirmar) o falló la conexión.</summary>
    public async Task<QueryOutcome?> RunAsync(string sql)
    {
        if (IsRunning || RefuseReadOnlyObject()) return null;
        if (Profile is not { } profile)
        {
            Status = _owner.Tree.IsEmpty ? Strings.RegisterFirst : Kind == EditorTabKind.Sql ? Strings.QueryPickDatabase : Strings.SearchPickDatabase;
            return null;
        }

        var statement = StatementClassifier.Classify(Dialect, sql);
        if (statement.Isql is { } isql)
        {
            // Una orden de isql sola no va al servidor: SET BAIL y EXIT valen dentro de un script (D-120).
            Status = AppServices.Screens.ClientCommandAlone(isql, profile);
            Messages = Status;
            SelectedResultTab = MessagesTab;
            return null;
        }
        var decision = SafetyPolicy.Evaluate(profile, statement, Context(profile, statement, sql, InTransaction));
        if (decision.Verdict == SafetyVerdict.Block)
        {
            Messages = string.Join(Environment.NewLine, decision.Reasons);
            Status = string.Format(Strings.Blocked, decision.Reasons[0]);
            SelectedResultTab = MessagesTab;
            return null;
        }
        if (decision.Verdict == SafetyVerdict.Confirm && !await _owner.ConfirmAsync(decision))
        {
            Status = Strings.NotRunCancelledInConfirmation;
            return null;
        }

        // Parámetros (F-25): «?» y «:nombre» se piden antes de ejecutar y van como valores, no pegados al SQL.
        var toRun = sql;
        IReadOnlyList<object?>? values = null;
        if (SqlParameters.Applies(Dialect, statement) && SqlParameters.Find(Dialect, sql) is { IsEmpty: false } parameters)
        {
            if (await _owner.RequestParametersAsync(parameters.Names) is not { } byName)
            {
                Status = Strings.ParamsCancelled;
                return null;
            }
            toRun = parameters.Sql;
            values = parameters.Values(byName);
        }

        IsRunning = true;
        _lastRunThrew = false;
        _cts = new CancellationTokenSource();
        Status = Strings.Connecting;
        try
        {
            var outcome = await ExecuteOneAsync(profile, toRun, statement, _cts.Token, values, historySql: sql);
            ShowOutcome(statement, outcome);
            if (await DescribeLockAsync(outcome.Error) is { } who)
            {
                Status = string.Format(Strings.Blocked, who) + ".";
                Messages = Status + Environment.NewLine + Environment.NewLine + Messages;
            }
            return outcome;
        }
        catch (Exception ex)
        {
            Status = string.Format(Strings.ErrorStatus, ex.Message);
            Messages = ex.ToString();
            _lastRunThrew = true;
            SelectedResultTab = MessagesTab;
            return null;
        }
        finally
        {
            InTransaction = _session?.InTransaction == true;
            IsRunning = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    /// <summary>Manda una sentencia (ya aprobada por la política de seguridad) y la registra en el historial.</summary>
    /// <param name="parameters">Los valores de los «?» (F-25).</param>
    /// <param name="historySql">Lo que se guarda en el historial: el SQL como se escribió, con sus «:nombre».</param>
    /// <param name="inScript">
    /// Es parte de un script: sin autocommit (D-120) y sin entrada propia en el historial, que guarda el script entero
    /// al final (D-121).
    /// </param>
    private async Task<QueryOutcome> ExecuteOneAsync(ConnectionProfile profile, string sql, StatementInfo statement, CancellationToken ct,
        IReadOnlyList<object?>? parameters = null, string? historySql = null, bool inScript = false)
    {
        var clock = Stopwatch.StartNew();
        var session = await EnsureSessionAsync(profile, ct);
        _resultsProfileId = profile.Id;
        Status = string.Format(Strings.Running, statement.Keyword);
        _runKeyword = statement.Keyword;
        _planWarning = null;
        _runClock.Restart();
        _waitTimer ??= new Avalonia.Threading.DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdateWaitingStatus());
        _waitTimer.Start();

        var channel = Channel.CreateBounded<object[][]>(new BoundedChannelOptions(64) { SingleReader = true, SingleWriter = true });
        var pump = Task.Run(() => PumpToUiAsync(channel.Reader, clock));
        var options = new ExecuteOptions(MaxRows: _owner.RowLimit, Parameters: parameters, InScript: inScript);
        QueryOutcome outcome;
        try
        {
            outcome = await Task.Run(() => session.ExecuteAsync(sql, statement, options,
                cols => Dispatcher.UIThread.Post(() =>
                {
                    Rows.Clear();
                    ColumnsChanged?.Invoke(cols);
                }),
                channel.Writer, ct,
                onPlan: (plan, explained) => Dispatcher.UIThread.Post(() => OnPlanKnown(plan, explained))));
            await pump;
        }
        finally
        {
            _waitTimer.Stop();
            _runKeyword = null;
        }
        // Un CREATE/ALTER/DROP puede cambiar tablas y procedimientos: el autocompletado se vuelve a leer.
        if (statement.Kind == StatementKind.Ddl && outcome.Error is null) _owner.InvalidateCatalog(profile.Id);
        Remember(sql, statement, outcome, parameters);
        if (!inScript) _owner.Record(profile, historySql ?? sql, statement, outcome);
        return outcome;
    }

    /// <summary>
    /// «Ver el plan sin ejecutar» (Ctrl+Shift+E): prepara la sentencia y muestra su plan, con el aviso si recorre una tabla
    /// entera, sin traer filas ni cambiar nada. Para mirar una consulta pesada antes de correrla en producción.
    /// </summary>
    public async Task ShowPlanOnlyAsync(string sql)
    {
        if (IsRunning || RefuseReadOnlyObject()) return;
        if (Profile is not { } profile)
        {
            Status = _owner.Tree.IsEmpty ? Strings.RegisterFirst : Kind == EditorTabKind.Sql ? Strings.QueryPickDatabase : Strings.SearchPickDatabase;
            return;
        }
        var statement = StatementClassifier.Classify(Dialect, sql);
        if (statement.Kind is not (StatementKind.Select or StatementKind.Dml or StatementKind.Execute))
        {
            Status = Strings.PlanOnlyNotApplicable;
            return;
        }
        // Con parámetros (F-25) se prepara con «?»: el plan no depende de los valores.
        var toPrepare = SqlParameters.Applies(Dialect, statement) && SqlParameters.Find(Dialect, sql) is { IsEmpty: false } parameters ? parameters.Sql : sql;
        IsRunning = true;
        _cts = new CancellationTokenSource();
        Status = Strings.PlanOnlyPreparing;
        try
        {
            var session = await EnsureSessionAsync(profile, _cts.Token);
            var (plan, explained) = await session.PlanAsync(toPrepare, _cts.Token);
            _resultsProfileId = profile.Id;
            Plan = FormatPlan(plan, explained);
            var scans = Dialect.FullScans(plan);
            _planWarning = scans.Count == 0 ? null : string.Format(Strings.PlanFullScanWarning, string.Join(", ", scans));
            SelectedResultTab = PlanTab;
            Status = Strings.PlanOnlyDone + (_planWarning is { } warning ? " · " + warning : "");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Status = string.Format(Strings.ErrorStatus, ex.Message.Split('\n', 2)[0].Trim());
            Messages = ex.Message;
            SelectedResultTab = MessagesTab;
        }
        finally
        {
            InTransaction = _session?.InTransaction == true;
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    /// <summary>El plan llega antes que las filas: se muestra y, si recorre una tabla entera, se avisa ya.</summary>
    private void OnPlanKnown(string? plan, bool explained)
    {
        Plan = FormatPlan(plan, explained);
        var scans = Dialect.FullScans(plan);
        _planWarning = scans.Count == 0 ? null : string.Format(Strings.PlanFullScanWarning, string.Join(", ", scans));
        UpdateWaitingStatus();
    }

    /// <summary>Mientras no llega ninguna fila: "Ejecutando SELECT… 12 s · Esc cancela" (y el aviso del plan, si hay).</summary>
    private void UpdateWaitingStatus()
    {
        // Solo mientras el estado sigue siendo «Ejecutando X…» (el de espera empieza igual).
        if (!IsRunning || _runKeyword is null || Rows.Count > 0
            || !Status.StartsWith(string.Format(Strings.Running, _runKeyword).TrimEnd('…'), StringComparison.Ordinal)) return;
        Status = string.Format(Strings.RunningWaiting, _runKeyword, _runClock.Elapsed.TotalSeconds) + (_planWarning is { } w ? " · " + w : "");
    }

    /// <summary>«Plan detallado» o «Plan» y el texto del plan; «(sin plan)» si el servidor no lo dio.</summary>
    private static string FormatPlan(string? plan, bool explained) =>
        plan is null ? Strings.NoPlan : $"{(explained ? Strings.PlanDetailed : Strings.PlanTab)}{Environment.NewLine}{Environment.NewLine}{plan}";

    /// <summary>Aviso del plan de la última ejecución ("⚠ lectura completa de …"), o null.</summary>
    public string? PlanWarning => _planWarning;

    /// <summary>Número de la transacción de escritura de la pestaña (si tiene una abierta).</summary>
    internal long? TransactionId => _session?.TransactionId;

    /// <summary>Dice quién tiene tomado el registro en un error de bloqueo: otra pestaña de FbStudio u otra conexión (MON$).</summary>
    internal async Task<string?> DescribeLockAsync(string? error)
    {
        if (Dialect.LockingTransaction(error) is not { } id || Profile is not { } profile) return null;
        if (_owner.Tabs.FirstOrDefault(t => t != this && t.TransactionId == id) is { } holder)
            return string.Format(Strings.LockHeldByTab, holder.BaseTitle, id);
        TransactionOwner? owner = null;
        try { owner = await _owner.WithExplorerAsync(profile, e => e.TransactionOwnerAsync(id)); }
        catch { /* sin MON$ igual se informa el número */ }
        return owner is null
            ? string.Format(Strings.LockHeldByOther, id)
            : string.Format(Strings.LockHeldBy, id, owner.User, owner.Address, owner.Process, owner.Since);
    }

    /// <summary>Con más sentencias que esto, F9 corre el script sin grilla (Ctrl+F9 lo pide siempre).</summary>
    public const int LongScript = 200;

    /// <summary>Sin grilla y con más sentencias que esto, el registro lista solo los errores y un resumen por tipo.</summary>
    public const int LogEachStatementUpTo = 500;

    /// <summary>
    /// F9: ejecuta un texto (todo el editor, la selección o la sentencia del cursor). Con una sola
    /// sentencia es una ejecución normal; con varias, un script en orden, en la misma transacción y sin autocommit, que se
    /// detiene en el primer error (y deshace lo pendiente del script) o sigue: SET BAIL del script, si no producción, si
    /// no Opciones → Consultas (D-120). Un COMMIT o ROLLBACK escrito en el script se ejecuta como cualquier sentencia.
    /// Ctrl+F9, o un script de más de <see cref="LongScript"/> sentencias, corre sin grilla.
    /// </summary>
    /// <param name="text">Texto a ejecutar.</param>
    /// <param name="offset">Dónde empieza <paramref name="text"/> dentro del editor (para las líneas y los errores).</param>
    /// <param name="scope">Qué parte del editor es: se avisa en la barra de estado si no es todo.</param>
    /// <param name="asScript">Ctrl+F9: como script sin grilla aunque sea una sola sentencia.</param>
    public async Task RunTextAsync(string text, int offset, ExecutionScope scope, bool asScript = false)
    {
        if (IsRunning || RefuseReadOnlyObject()) return;
        var statements = SqlScriptSplitter.Split(Dialect, text)
            .Select(s => (Span: s with { Start = s.Start + offset }, Info: StatementClassifier.Classify(Dialect, s.Text)))
            .Where(s => s.Info.Kind != StatementKind.Empty)
            .ToList();
        if (statements.Count == 0)
        {
            Status = Strings.NothingToRun;
            return;
        }
        var notice = ScopeNotice(scope, statements[0].Span.Start, statements[^1].Span.Start + statements[^1].Span.Length);

        if (statements.Count == 1 && !asScript)
        {
            var outcome = await RunAsync(statements[0].Span.Text);
            if (outcome?.Error is { } error && Dialect.ErrorPosition(error) is { } position)
            {
                var at = position.InDocument(Document.Text, statements[0].Span.Start);
                GoTo(at.Line, at.Column);
            }
            if (notice is not null && outcome is not null) Status += " · " + notice;
            return;
        }
        var gridless = asScript || statements.Count > LongScript;
        await RunScriptAsync(text, statements, notice, gridless, automatic: gridless && !asScript);
    }

    /// <summary>
    /// Consulta → «Ejecutar script desde archivo…»: un .sql (por grande que sea) corre entero sin pasar por el editor,
    /// sin grilla como Ctrl+F9: la misma revisión de seguridad antes de empezar, parar o seguir ante errores, y el registro
    /// en Mensajes con los renglones del archivo. El historial guarda el nombre del archivo, no su contenido.
    /// </summary>
    public async Task RunFileAsync(string path)
    {
        if (IsRunning || RefuseReadOnlyObject()) return;
        string text;
        try
        {
            text = await File.ReadAllTextAsync(path, Core.Import.ImportFile.DetectEncoding(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = string.Format(Strings.ScriptFileReadFailed, Path.GetFileName(path), ex.Message);
            return;
        }
        var statements = SqlScriptSplitter.Split(Dialect, text)
            .Select(s => (Span: s, Info: StatementClassifier.Classify(Dialect, s.Text)))
            .Where(s => s.Info.Kind != StatementKind.Empty)
            .ToList();
        if (statements.Count == 0)
        {
            Status = string.Format(Strings.ScriptFileEmpty, Path.GetFileName(path));
            return;
        }
        var file = new ScriptFile(Path.GetFileName(path), text);
        await RunScriptAsync(text, statements, string.Format(Strings.ScriptFromFile, file.Name), gridless: true, automatic: false, file);
    }

    /// <summary>Un script leído de un archivo: su nombre y en qué renglón cae cada posición (sin cargarlo en el editor).</summary>
    private sealed class ScriptFile(string name, string text)
    {
        private readonly int[] _lineStarts = [0, .. text.Select((c, i) => (c, i)).Where(x => x.c == '\n').Select(x => x.i + 1)];

        public string Name { get; } = name;

        public int Line(int offset)
        {
            var i = Array.BinarySearch(_lineStarts, offset);
            return (i >= 0 ? i : ~i - 1) + 1;
        }
    }

    /// <param name="gridless">
    /// Sin grilla (para scripts largos): sin plan ni lecturas por tabla, la grilla queda como estaba, una sola entrada
    /// en el historial y el avance cada 200 ms.
    /// </param>
    /// <param name="automatic">Se eligió sin grilla por el largo del script (se avisa).</param>
    /// <param name="file">El script viene de un archivo: los renglones son los del archivo y el cursor del editor no se mueve.</param>
    private async Task RunScriptAsync(string text, List<(StatementSpan Span, StatementInfo Info)> statements, string? notice,
        bool gridless, bool automatic, ScriptFile? file = null)
    {
        int LineOf(int offset) => file?.Line(offset) ?? this.LineOf(offset);
        // El renglón de una sentencia es el de su primera palabra, no el del comentario que la precede.
        int StatementLine(StatementSpan s) => LineOf(s.Start + FirstTokenOffset(s.Text));

        if (Profile is not { } profile)
        {
            Status = _owner.Tree.IsEmpty ? Strings.RegisterFirst : Kind == EditorTabKind.Sql ? Strings.QueryPickDatabase : Strings.SearchPickDatabase;
            return;
        }

        // Los parámetros se piden solo con una sentencia sola (en un script no se sabría a cuál va cada «?»).
        if (statements.Any(s => SqlParameters.Applies(Dialect, s.Info) && !SqlParameters.Find(Dialect, s.Span.Text).IsEmpty))
        {
            Status = Strings.ParamsOnlySingle;
            Messages = Status;
            SelectedResultTab = MessagesTab;
            return;
        }

        // Órdenes de isql que FbStudio no ejecuta (SHELL, INPUT, CONNECT…): no corre nada (D-120).
        var rejected = statements.Where(s => s.Info.Isql is { IsRejected: true }).ToList();
        if (rejected.Count > 0)
        {
            Status = string.Format(Strings.ScriptIsqlRejected, StatementLine(rejected[0].Span), rejected[0].Info.Isql!.Name);
            Messages = Status + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine,
                rejected.Select(r => string.Format(Strings.ScriptLineReason, StatementLine(r.Span), AppServices.Screens.ClientCommandNote(r.Info.Isql!, profile, bail: false))));
            SelectedResultTab = MessagesTab;
            return;
        }

        // Seguridad: se revisa todo el script antes de mandar la primera sentencia. La transacción de escritura queda
        // abierta desde lo primero que modifica hasta un COMMIT o ROLLBACK del script.
        var open = InTransaction;
        var decisions = new List<(StatementSpan Span, StatementInfo Info, SafetyContext Context, SafetyDecision Decision)>();
        foreach (var (span, info) in statements)
        {
            var context = Context(profile, info, span.Text, open);
            decisions.Add((span, info, context, SafetyPolicy.Evaluate(profile, info, context)));
            if (info.Kind == StatementKind.Transaction && info.Keyword is "COMMIT" or "ROLLBACK") open = false;
            else if (info.Modifies || info.Keyword == "SAVEPOINT") open = true;
        }
        var blocked = decisions.FirstOrDefault(d => d.Decision.Verdict == SafetyVerdict.Block);
        if (blocked.Decision is not null)
        {
            Messages = string.Format(Strings.ScriptLineReason, StatementLine(blocked.Span), string.Join(Environment.NewLine, blocked.Decision.Reasons));
            Status = string.Format(Strings.ScriptBlocked, blocked.Decision.Reasons[0]);
            SelectedResultTab = MessagesTab;
            return;
        }
        var risky = decisions.Where(d => d.Decision.Verdict == SafetyVerdict.Confirm).ToList();
        if (risky.Count > 0)
        {
            var reasons = new List<string>();
            var production = risky.Count(d => profile.IsProduction && d.Info.Modifies);
            if (production > 0) reasons.Add(string.Format(Strings.ScriptModifiesProduction, production, profile.Name));
            reasons.AddRange(risky.Where(d => d.Info.AffectsAllRows).Select(d => string.Format(Strings.ScriptNoWhere, StatementLine(d.Span), d.Info.Keyword)));
            reasons.AddRange(risky.Where(d => d.Context.Routines.Count > 0)
                .Select(d => string.Format(Strings.ScriptRoutineInTransaction, StatementLine(d.Span), string.Join(", ", d.Context.Routines))));
            // En producción se detiene en el primer error, salvo que el script diga SET BAIL OFF y siga algo después.
            if (profile.IsProduction)
            {
                var willBail = true;
                for (var k = 0; k < statements.Count; k++)
                {
                    if (statements[k].Info.Isql is not { Kind: IsqlKind.Bail } bailCommand) continue;
                    willBail = bailCommand.Switch ?? !willBail;
                    if (!willBail && statements.Skip(k + 1).Any(s => s.Info.Kind != StatementKind.Isql))
                        reasons.Add(string.Format(Strings.ScriptBailOffProduction, StatementLine(statements[k].Span), bailCommand.Text));
                }
            }
            if (!await _owner.ConfirmAsync(new SafetyDecision(SafetyVerdict.Confirm, reasons)))
            {
                Status = Strings.ScriptCancelledInConfirmation;
                return;
            }
        }

        // Ante un error (D-120): en producción se detiene siempre; en Desarrollo y Prueba, lo que diga Opciones. Un SET BAIL
        // ON u OFF del script manda desde su línea, en cualquier entorno.
        var bail = profile.IsProduction || _owner.Options.ScriptStopOnError;
        var detailed = !gridless || statements.Count <= LogEachStatementUpTo;
        IsRunning = true;
        _cts = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        var progress = Stopwatch.StartNew();
        var log = new StringBuilder();
        var done = 0;
        var errorLines = new List<int>();
        string? firstError = null;
        var stopped = false;   // por un error (si se para en el primero) o porque se cortó la conexión
        var cancelled = false;
        string? lockNote = null;
        long affected = 0;
        var byKeyword = new Dictionary<string, (int Count, long Rows)>(StringComparer.Ordinal);
        (StatementInfo Info, QueryOutcome Outcome)? lastWithRows = null;
        var ignored = 0;                    // órdenes de isql que no se ejecutan
        (int Line, string Name)? ended = null; // un QUIT o EXIT terminó el script
        int? lastCommitLine = null;         // el último COMMIT que hizo el script
        var pending = false;                // el script escribió algo que todavía no confirmó
        (StatementSpan Span, StatementInfo Info, int Line, int ErrorLine)? failed = null;
        ScriptUndo? undo = null;
        string? undoError = null;
        IQuerySession? session = null;
        try
        {
            // Si ya había una transacción abierta, un savepoint: el corte deshace solo lo del script.
            session = await EnsureSessionAsync(profile, _cts.Token);
            await session.BeginScriptAsync(_cts.Token);
            for (var i = 0; i < statements.Count; i++)
            {
                var (span, info) = statements[i];
                if (_cts.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }
                var line = StatementLine(span);
                if (info.Isql is { } isql)
                {
                    // Una orden de isql no va al servidor: SET BAIL cambia qué pasa ante un error, QUIT/EXIT termina y
                    // las demás se anotan (las rechazadas ya frenaron el script antes de empezar).
                    if (isql.Kind == IsqlKind.Bail) bail = isql.Switch ?? !bail;
                    else if (isql.IsIgnored) ignored++;
                    log.AppendLine(string.Format(Strings.ScriptLogIsql, line, AppServices.Screens.ClientCommandNote(isql, profile, bail)));
                    done++;
                    if (isql.Kind == IsqlKind.End)
                    {
                        ended = (line, isql.Name);
                        break;
                    }
                    continue;
                }
                // Sin grilla puede haber miles de sentencias: el avance se muestra cada 200 ms.
                if (!gridless || i == 0 || progress.ElapsedMilliseconds >= 200)
                {
                    Status = gridless
                        ? string.Format(Strings.ScriptProgressFast, i + 1, statements.Count, (double)i / statements.Count, errorLines.Count)
                        : string.Format(Strings.ScriptProgress, i + 1, statements.Count, info.Keyword, line);
                    progress.Restart();
                }
                var outcome = gridless
                    ? await ExecuteInScriptAsync(profile, span.Text, info, _cts.Token)
                    : await ExecuteOneAsync(profile, span.Text, info, _cts.Token, inScript: true);
                if (outcome.Error is not null)
                {
                    // El renglón exacto si Firebird lo dice (en un EXECUTE BLOCK, el de la EXCEPTION); cuenta desde el
                    // principio del texto mandado, comentario incluido.
                    var position = Dialect.ErrorPosition(outcome.Error);
                    var errorLine = position is { } p ? LineOf(span.Start) + p.Line - 1 : line;
                    errorLines.Add(errorLine);
                    log.AppendLine(string.Format(Strings.ScriptLogError, line, info.Keyword, ShortError(outcome.Error)));
                    if (firstError is null)
                    {
                        // El cursor va al primer error (salvo en un script de un archivo, que no está en el editor); si es
                        // un bloqueo, se dice quién tiene el registro.
                        firstError = outcome.Error;
                        failed = (span, info, line, errorLine);
                        lockNote = await DescribeLockAsync(outcome.Error);
                        if (file is null && position is { } at)
                        {
                            var there = at.InDocument(Document.Text, span.Start);
                            GoTo(there.Line, there.Column);
                        }
                        else if (file is null)
                        {
                            GoTo(line, 1);
                        }
                    }
                    // Una sentencia que falla se deshace sola. Si sigue, lo anterior queda en la transacción; si se
                    // detiene, abajo se deshace lo pendiente del script.
                    if (bail)
                    {
                        stopped = true;
                        break;
                    }
                    continue;
                }
                if (outcome.Cancelled)
                {
                    log.AppendLine(string.Format(Strings.ScriptLogCancelled, line, info.Keyword));
                    cancelled = true;
                    break;
                }
                done++;
                if (info.Kind == StatementKind.Transaction && info.Keyword is "COMMIT" or "ROLLBACK")
                {
                    pending = false;
                    if (info.Keyword == "COMMIT") lastCommitLine = line;
                }
                else if (info.Modifies || info.Keyword == "SAVEPOINT")
                {
                    pending = true;
                }
                if (outcome.RecordsAffected > 0) affected += outcome.RecordsAffected;
                var k = byKeyword.GetValueOrDefault(info.Keyword);
                byKeyword[info.Keyword] = (k.Count + 1, k.Rows + (outcome.Columns.Length > 0 ? outcome.RowsFetched : Math.Max(0, outcome.RecordsAffected)));
                if (detailed) log.AppendLine(string.Format(Strings.ScriptLogOk, line, Describe(info, outcome, gridless)));
                if (!gridless && outcome.Columns.Length > 0) lastWithRows = (info, outcome);
            }
        }
        catch (Exception ex)
        {
            log.AppendLine($"✗ {ex.Message}");
            firstError ??= ex.Message;
            stopped = true;
        }
        finally
        {
            // Se detuvo por un error: se deshace lo que el script dejó sin confirmar (como isql con SET BAIL ON). Lo que
            // confirmaron sus COMMIT queda, y lo que la pestaña tenía pendiente de antes también (D-120).
            if (stopped && session is not null)
            {
                try { undo = await session.UndoScriptAsync(); }
                catch (Exception ex) { undoError = ex.Message.Split('\n', 2)[0].Trim(); }
            }
            if (session is not null)
            {
                try { await session.EndScriptAsync(); }
                catch (Exception) { /* la conexión pudo cortarse: el savepoint se va con ella */ }
            }
            InTransaction = _session?.InTransaction == true;
            IsRunning = false;
            _cts.Dispose();
            _cts = null;
        }

        if (lastWithRows is { } last)
        {
            Plan = FormatPlan(last.Outcome.Plan, last.Outcome.PlanIsExplained);
            Stats = FormatStats(last.Outcome);
        }
        var summary = string.Format(Strings.ScriptSummary, done, statements.Count, clock.Elapsed.TotalSeconds);
        if (errorLines.Count == 1 && !stopped)
            summary += " · " + string.Format(Strings.ScriptErrorAt, errorLines[0]);
        else if (errorLines.Count > 0 && !stopped)
            summary += " · " + string.Format(Strings.ScriptErrorsAt, errorLines.Count, ListLines(errorLines));
        else if (stopped)
            summary += " · " + (errorLines.Count > 0 ? string.Format(Strings.ScriptStoppedAtLine, errorLines[0]) : Strings.ScriptStopped);
        if (stopped)
            summary += " · " + (undoError is not null ? Strings.ScriptUndoFailedShort : pending ? Strings.ScriptUndone : Strings.ScriptNothingPending);
        if (ended is { } end) summary += " · " + string.Format(Strings.ScriptEndedAt, end.Line, end.Name);
        if (ignored > 0) summary += " · " + string.Format(Strings.ScriptIsqlSkipped, ignored);
        if (lockNote is not null) summary += " · " + lockNote;
        else if (cancelled) summary += " · " + Strings.ScriptCancelled;
        if (gridless) summary += " · " + (automatic ? string.Format(Strings.ScriptGridlessAuto, LongScript) : Strings.ScriptGridless);
        if (InTransaction) summary += Strings.TransactionOpenSuffix;
        if (InTransaction && AutoCommit) summary += " · " + Strings.ScriptNoAutoCommit;
        if (notice is not null) summary += " · " + notice;

        var head = new StringBuilder(summary).AppendLine().AppendLine();
        if (stopped)
        {
            var detail = undoError is not null ? string.Format(Strings.ScriptUndoFailed, undoError)
                : !pending ? lastCommitLine is { } kept ? string.Format(Strings.ScriptNothingPendingAfterCommit, kept) : Strings.ScriptNothingPendingDetail
                : undo == ScriptUndo.ToScriptStart ? Strings.ScriptUndoneKeptBefore
                : lastCommitLine is { } committed ? string.Format(Strings.ScriptUndoneAfterCommit, committed) : Strings.ScriptUndoneAll;
            head.AppendLine(detail).AppendLine();
        }
        if (!detailed)
        {
            // Script largo: un renglón por tipo de sentencia; abajo, solo los errores.
            foreach (var (keyword, (count, rows)) in byKeyword.OrderByDescending(e => e.Value.Count))
                head.AppendLine(string.Format(Strings.ScriptByKeyword, keyword, count, rows));
            head.AppendLine();
        }
        if (failed is { } f)
        {
            // La sentencia que falló: dónde, cómo empieza y el error completo.
            log.AppendLine().AppendLine(f.ErrorLine == f.Line
                ? string.Format(Strings.ScriptFailedStatement, f.Line, f.Info.Keyword)
                : string.Format(Strings.ScriptFailedInside, f.Line, f.Info.Keyword, f.ErrorLine));
            log.AppendLine(Excerpt(f.Span.Text[FirstTokenOffset(f.Span.Text)..])).AppendLine();
            log.AppendLine(firstError);
        }
        else if (firstError is not null)
        {
            log.AppendLine().AppendLine(firstError);
        }
        Messages = head.ToString() + log;
        Status = summary;
        SelectedResultTab = !gridless && errorLines.Count == 0 && !stopped && lastWithRows is not null ? 0 : MessagesTab;

        // El historial guarda el script una vez, entero como se ejecutó (la selección o todo el editor), con grilla o
        // sin ella (D-121); de un archivo, su nombre (D-92).
        _owner.RecordScript(profile, file is null ? text : string.Format(Strings.ScriptFileHistory, file.Name, statements.Count), new QueryOutcome
        {
            TotalTime = clock.Elapsed,
            RecordsAffected = (int)Math.Min(affected, int.MaxValue),
            Cancelled = cancelled,
            Error = firstError,
        });
    }

    /// <summary>
    /// El error en un renglón, con lo que dice algo: «Column unknown · NO_EXISTE» en vez de «Dynamic SQL Error» (las
    /// líneas genéricas y la posición se saltean; el texto completo del primer error va al final del registro).
    /// </summary>
    internal static string ShortError(string error)
    {
        var useful = error.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0
                        && !l.StartsWith("Dynamic SQL Error", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("SQL error code", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("At line", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("At block", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("At procedure", StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToList();
        return useful.Count > 0 ? string.Join(" · ", useful) : error.Split('\n', 2)[0].Trim();
    }

    /// <summary>Dónde empieza la primera palabra de una sentencia, pasados los comentarios del principio.</summary>
    private int FirstTokenOffset(string statement) => SqlLexer.Tokenize(Dialect, statement).Select(t => t.Start).FirstOrDefault();

    /// <summary>Los primeros renglones de una sentencia, con sangría, para el registro (y «…» si sigue).</summary>
    internal static string Excerpt(string statement, int lines = 6)
    {
        var all = statement.Replace("\r\n", "\n").Split('\n');
        var shown = all.Take(lines).Select(l => "    " + l.TrimEnd());
        return string.Join(Environment.NewLine, all.Length > lines ? shown.Append("    …") : shown);
    }

    /// <summary>«3, 7, 12» (y «…» pasadas las diez).</summary>
    private static string ListLines(List<int> lines) =>
        string.Join(", ", lines.Take(10)) + (lines.Count > 10 ? ", …" : "");

    /// <summary>
    /// Una sentencia del modo sin grilla: sin plan ni lecturas por tabla y sin tocar la grilla (las filas de un SELECT
    /// solo se cuentan). No va al historial de a una: el script entero se guarda al final.
    /// </summary>
    private async Task<QueryOutcome> ExecuteInScriptAsync(ConnectionProfile profile, string sql, StatementInfo statement, CancellationToken ct)
    {
        var session = await EnsureSessionAsync(profile, ct);
        var discard = Channel.CreateUnbounded<object[][]>();
        var options = new ExecuteOptions(MaxRows: _owner.RowLimit, Script: true, InScript: true);
        var outcome = await Task.Run(() => session.ExecuteAsync(sql, statement, options, _ => { }, discard.Writer, ct));
        if (statement.Kind == StatementKind.Ddl && outcome.Error is null) _owner.InvalidateCatalog(profile.Id);
        return outcome;
    }

    private static string Describe(StatementInfo info, QueryOutcome o, bool gridless = false) =>
        o.Columns.Length > 0
            ? string.Format(gridless ? Strings.ScriptRowsCounted : Strings.ScriptRows, info.Keyword, o.RowsFetched) + (o.LimitReached ? Strings.ScriptLimitReached : "")
            : info.Kind == StatementKind.Transaction
                ? string.Format(Strings.StatementDone, info.Keyword)
                : $"{info.Keyword}: {(o.RecordsAffected >= 0 ? string.Format(Strings.RowsAffected, o.RecordsAffected) : Strings.Executed)}";

    private int LineOf(int offset) => Document.GetLineByOffset(Math.Clamp(offset, 0, Document.TextLength)).LineNumber;

    private string? ScopeNotice(ExecutionScope scope, int start, int end) => scope switch
    {
        ExecutionScope.Selection when LineOf(start) == LineOf(end) => string.Format(Strings.ScopeSelectionLine, LineOf(start)),
        ExecutionScope.Selection => string.Format(Strings.ScopeSelectionLines, LineOf(start), LineOf(end)),
        ExecutionScope.Statement => string.Format(Strings.ScopeStatement, LineOf(start)),
        _ => null,
    };

    [RelayCommand]
    private Task CloseAsync() => _owner.CloseTabAsync(this);

    [RelayCommand(CanExecute = nameof(CanCompile))]
    private Task Compile() => CompileAsync();

    /// <summary>Con un perfil de solo lectura el botón queda deshabilitado (y CompileAsync igual lo bloquea).</summary>
    private bool CanCompile() => IsCompilable && !IsRunning && Profile?.ReadOnly != true;

    public string CompileHint => Profile?.ReadOnly == true
        ? Strings.CompileReadOnly
        : Strings.CompileHint;

    /// <summary>
    /// Compila el objeto de la pestaña: manda su CREATE OR ALTER (pasando por la política de seguridad) y, si sale bien,
    /// confirma enseguida: el DDL no queda en una transacción abierta. Si falla, la sentencia ya se deshizo y el cursor
    /// va a la línea del error.
    /// </summary>
    public async Task<bool> CompileAsync()
    {
        if (!IsCompilable || Object is not { } obj || IsRunning) return false;
        if (InTransaction)
        {
            Status = Strings.CompileOpenTransaction;
            return false;
        }
        var text = Document.Text;
        var statements = SqlScriptSplitter.Split(Dialect, text);
        if (statements.Count != 1)
        {
            Status = string.Format(Strings.CompileOneStatement, statements.Count);
            return false;
        }
        var span = statements[0];
        if (StatementClassifier.DdlObject(Dialect, span.Text) is not { } target)
        {
            Status = Strings.CompileNotCreateOrAlter;
            return false;
        }
        if (CompileMismatch(target, obj) is { } mismatch)
        {
            Status = mismatch;
            return false;
        }
        // Una rutina que puede estar sobrecargada (tiene firma): con otros argumentos, el DDL crearía o reemplazaría otra
        // versión. Si la firma no se puede leer (un %TYPE, sin conexión), se compila como antes.
        if (obj.Signature is { } signature && await WrittenSignatureAsync(span.Text) is { } written && written != signature)
        {
            Status = string.Format(Strings.CompileOtherObject, $"{obj.Schema}.{obj.Name}({written})", obj.DisplayName);
            return false;
        }

        var clock = Stopwatch.StartNew();
        var outcome = await RunAsync(span.Text);
        var error = outcome?.Error ?? (outcome is null && _lastRunThrew ? Messages : null);
        if (outcome is null || error is not null)
        {
            if (error is not null) ReportCompileError(error, text, span.Start);
            return false;
        }
        if (_session?.InTransaction == true)
        {
            try
            {
                await _session.CommitAsync();
            }
            catch (Exception ex)
            {
                // Algunos errores aparecen recién al confirmar (p. ej. objeto en uso): se deshace y se informa.
                try { await _session.RollbackAsync(); } catch { /* la sesión se cierra igual al cerrar la pestaña */ }
                InTransaction = _session.InTransaction;
                ReportCompileError(ex.Message, text, span.Start);
                return false;
            }
            InTransaction = false;
        }
        MarkSaved();
        Status = string.Format(Strings.Compiled, DbObjectKinds.Singular(obj.Kind), obj.Name, clock.ElapsedMilliseconds);
        Messages = Status;
        _ = LoadDependenciesAsync(); // al compilar pueden cambiar
        return true;
    }

    /// <summary>La firma de la rutina que crea el DDL, como la lee el motor; null si no la sabe o no se pudo leer.</summary>
    private async Task<string?> WrittenSignatureAsync(string ddl)
    {
        if (Profile is not { } profile) return null;
        try
        {
            return await _owner.WithExplorerAsync(profile, e => e.RoutineSignatureAsync(ddl));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Por qué el DDL no es del objeto de la pestaña, o null si lo es. En Firebird, por el nombre. Con schemas, también por
    /// el schema (en un trigger, por su tabla con su schema): sin el schema escrito, el servidor lo crearía donde diga el
    /// camino de búsqueda, que puede ser otro.
    /// </summary>
    internal static string? CompileMismatch(DdlTargetName target, DbObject obj)
    {
        if (obj.Schema is null)
            return target.Name == obj.Name ? null : string.Format(Strings.CompileOtherObject, target.Name, obj.Name);
        if (obj.Kind == DbObjectKind.Trigger)
        {
            // El nombre de un trigger no lleva schema: es el de su tabla.
            var shown = $"{obj.Name} ON {obj.Schema}.{obj.Owner}";
            if (target.Name != obj.Name || (target.Table is { } table && (table != obj.Owner || (target.TableSchema is { } s && s != obj.Schema))))
                return string.Format(Strings.CompileOtherObject,
                    target.Table is null ? target.Name : $"{target.Name} ON {Qualified(target.TableSchema, target.Table)}", shown);
            return target.Table is not null && target.TableSchema is null ? string.Format(Strings.CompileNoSchema, shown) : null;
        }
        if (target.Name != obj.Name || (target.Schema is not null && target.Schema != obj.Schema))
            return string.Format(Strings.CompileOtherObject, Qualified(target.Schema, target.Name), obj.DisplayName);
        return target.Schema is null ? string.Format(Strings.CompileNoSchema, $"{obj.Schema}.{obj.Name}") : null;

        static string Qualified(string? schema, string name) => schema is null ? name : $"{schema}.{name}";
    }

    private void ReportCompileError(string error, string document, int statementStart)
    {
        Messages = error;
        SelectedResultTab = MessagesTab;
        var summary = CompileErrorSummary(error);
        if (Dialect.ErrorPosition(error) is { } position)
        {
            var at = position.InDocument(document, statementStart);
            GoTo(at.Line, at.Column);
            Status = string.Format(Strings.CompileFailedAt, at.Line, at.Column, summary);
        }
        else
        {
            Status = string.Format(Strings.CompileFailed, summary);
        }
    }

    /// <summary>Las líneas útiles del error de Firebird, sin las genéricas ("unsuccessful metadata update", "SQL error code").</summary>
    private static string CompileErrorSummary(string error)
    {
        var useful = error.Split('\n')
            .Select(l => l.Trim().TrimStart('-').Trim())
            .Where(l => l.Length > 0
                        && !l.StartsWith("unsuccessful metadata update", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("Dynamic SQL Error", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("SQL error code", StringComparison.OrdinalIgnoreCase)
                        && !l.EndsWith(" failed", StringComparison.OrdinalIgnoreCase))
            .Take(3);
        var summary = string.Join(" · ", useful);
        return summary.Length > 0 ? summary : error.Split('\n', 2)[0].Trim();
    }

    /// <summary>Vuelve a leer el DDL del objeto desde la base (descarta los cambios sin compilar, preguntando).</summary>
    [RelayCommand]
    private async Task ReloadAsync()
    {
        if (Kind != EditorTabKind.Object || Object is not { } obj || Profile is not { } profile || IsRunning) return;
        if (IsModified && !await _owner.ConfirmDiscardAsync(new DiscardPrompt(string.Format(Strings.ReloadDiscardChanges, obj.Name), Strings.DiscardAndReload)))
            return;
        try
        {
            var script = await _owner.ScriptAsync(profile, obj);
            Document.Text = script.Ddl;
            MarkSaved();
            Description = script.Description;
            Status = string.Format(Strings.DdlReloaded, obj.Name);
            _ = LoadDependenciesAsync();
        }
        catch (Exception ex)
        {
            Status = string.Format(Strings.DdlReloadFailed, ex.Message);
        }
    }

    /// <summary>Lee qué usa el objeto y quién lo usa (pestaña Dependencias).</summary>
    public async Task LoadDependenciesAsync()
    {
        if (Object is not { } obj || Profile is not { } profile) return;
        DependenciesStatus = Strings.DependenciesReading;
        try
        {
            var all = await _owner.DependenciesAsync(profile, obj);
            Uses = all.Where(d => d.Direction == DependencyDirection.Uses).Select(d => new DependencyRow(d)).ToList();
            UsedBy = all.Where(d => d.Direction == DependencyDirection.UsedBy).Select(d => new DependencyRow(d)).ToList();
            DependenciesStatus = UsedBy.Count == 0
                ? Strings.DependenciesNone
                : Strings.DependenciesHint;
        }
        catch (Exception ex)
        {
            DependenciesStatus = string.Format(Strings.DependenciesFailed, ex.Message);
        }
    }

    public Task OpenDependencyAsync(DependencyRow row) =>
        Profile is { } profile ? _owner.OpenObjectAsync(profile, new DbObject(row.Dependency.Kind, row.Dependency.Name)) : Task.CompletedTask;

    /// <summary>El texto actual pasa a ser "lo que está en la base" (después de leer o compilar).</summary>
    public void MarkSaved()
    {
        _savedText = Document.Text;
        IsModified = false;
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel()
    {
        _cts?.Cancel();
        OnCancelRequested();
        Status = Strings.Cancelling;
    }

    [RelayCommand(CanExecute = nameof(CanEndTransaction))]
    private async Task CommitAsync()
    {
        if (_session is null) return;
        await _session.CommitAsync();
        InTransaction = _session.InTransaction;
        Status = Strings.CommitDone;
    }

    [RelayCommand(CanExecute = nameof(CanEndTransaction))]
    private async Task RollbackAsync()
    {
        if (_session is null) return;
        await _session.RollbackAsync();
        InTransaction = _session.InTransaction;
        Status = Strings.RollbackDone;
    }

    private bool CanEndTransaction() => InTransaction && !IsRunning;

    public void GoTo(int line, int column) => GoToRequested?.Invoke(line, column);

    /// <summary>Las pestañas especiales (búsqueda) cancelan su propio trabajo con Esc.</summary>
    protected virtual void OnCancelRequested()
    {
    }

    /// <summary>
    /// Ubica un resultado de la búsqueda en el DDL de la pestaña: la fuente va al final del DDL, así que la línea se
    /// traslada exacta; si no coincide (paquetes, texto editado), se busca el texto.
    /// </summary>
    public void GoToSearchHit(MetadataSearchHit hit, string term)
    {
        var lines = Document.Text.ReplaceLineEndings("\n").Split('\n');
        var needle = hit.Area == SearchArea.Column && hit.Detail is { } column ? column : term;
        var target = 0;
        if (hit.Line is { } line && line >= 1 && line <= lines.Length && lines[line - 1].Contains(needle, StringComparison.OrdinalIgnoreCase))
            target = line;
        if (target == 0) target = Array.FindIndex(lines, l => l.Contains(needle, StringComparison.OrdinalIgnoreCase)) + 1;
        if (target == 0) return;
        GoTo(target, lines[target - 1].IndexOf(needle, StringComparison.OrdinalIgnoreCase) + 1);
    }

    private async Task<IQuerySession> EnsureSessionAsync(ConnectionProfile profile, CancellationToken ct)
    {
        if (_session is not null && _session.Profile.Id == profile.Id)
        {
            _session.LockTimeout = _owner.LockTimeout; // la opción pudo cambiar desde la última ejecución
            ApplyTransactionMode(_session);
            return _session;
        }
        var password = _owner.ProfileStore.GetPassword(profile.Id)
                       ?? throw new InvalidOperationException(string.Format(Strings.NoSavedPassword, profile.Name));
        var session = AppServices.EngineFor(profile).CreateQuerySession(profile, password);
        session.LockTimeout = _owner.LockTimeout;
        ApplyTransactionMode(session);
        await session.OpenAsync(ct);
        _session = session;
        _ = _owner.CatalogFor(profile); // si todavía no está, empieza a cargarse para autocompletar
        return session;
    }

    // ---------- autocommit y aislamiento (D-84), solo en Desarrollo y Prueba ----------

    /// <summary>Confirmar cada sentencia que escribe al terminar bien. En producción o solo lectura no se puede.</summary>
    [ObservableProperty] private bool _autoCommit;

    /// <summary>Aislamiento de la próxima transacción de escritura (índice de <see cref="Isolations"/>).</summary>
    [ObservableProperty] private int _isolationIndex;

    public IReadOnlyList<string> Isolations { get; } = [Strings.IsolationReadCommitted, Strings.IsolationSnapshot, Strings.IsolationTableStability];

    /// <summary>Se elige en Desarrollo y Prueba, sin transacción abierta ni algo ejecutándose.</summary>
    public bool CanChooseTransactionMode => Profile is { IsProduction: false, ReadOnly: false } && !InTransaction && !IsRunning;

    public string TransactionModeTip => Profile is { IsProduction: true } or { ReadOnly: true } ? Strings.TransactionModeProductionTip
        : InTransaction ? Strings.TransactionModeOpenTip
        : Strings.TransactionModeTip;

    private TransactionIsolation Isolation => (TransactionIsolation)Math.Clamp(IsolationIndex, 0, Isolations.Count - 1);

    private void ApplyTransactionMode(IQuerySession session)
    {
        var allowed = Profile is { IsProduction: false, ReadOnly: false };
        session.AutoCommit = allowed && AutoCommit;
        if (!session.InTransaction) session.Isolation = allowed ? Isolation : TransactionIsolation.ReadCommitted;
    }

    partial void OnAutoCommitChanged(bool value)
    {
        if (_session is not null) ApplyTransactionMode(_session);
    }

    partial void OnIsolationIndexChanged(int value)
    {
        if (_session is not null) ApplyTransactionMode(_session);
    }

    private void ShowOutcome(StatementInfo statement, QueryOutcome o)
    {
        Plan = FormatPlan(o.Plan, o.PlanIsExplained);
        Stats = FormatStats(o);
        var tx = o.TransactionOpen ? Strings.TransactionOpenSuffix : o.AutoCommitted ? Strings.AutoCommittedSuffix : "";
        if (o.Error is not null)
        {
            Status = string.Format(Strings.ErrorStatus, o.Error.Split('\n', 2)[0].Trim());
            Messages = o.Error;
            SelectedResultTab = MessagesTab;
        }
        else if (o.Cancelled)
        {
            Status = string.Format(Strings.CancelledAfter, Rows.Count, o.TotalTime.TotalSeconds, o.CancelLatency?.TotalMilliseconds) + tx;
        }
        else if (o.Columns.Length == 0)
        {
            Status = statement.Kind == StatementKind.Transaction
                ? string.Format(Strings.StatementDone, statement.Keyword) + "."
                : string.Format(Strings.StatementTook, statement.Keyword, o.RecordsAffected >= 0 ? string.Format(Strings.RowsAffected, o.RecordsAffected) : Strings.Executed, o.TotalTime.TotalMilliseconds) + tx;
            Messages = Status;
            SelectedResultTab = MessagesTab;
        }
        else
        {
            Status = string.Format(Strings.RowsIn, Rows.Count, o.TotalTime.TotalSeconds)
                     + (o.LimitReached ? string.Format(Strings.LimitReached, _owner.RowLimit) : "") + tx
                     + (_planWarning is { } w && o.TotalTime > TimeSpan.FromSeconds(1) ? " · " + w : "");
            SelectedResultTab = 0;
        }
    }

    private void Remember(string sql, StatementInfo statement, QueryOutcome o, IReadOnlyList<object?>? parameters = null)
    {
        if (o.Columns.Length == 0 || o.Error is not null) return;
        _lastSql = sql;
        _lastParameters = parameters;
        _lastStatement = statement;
        _lastColumns = o.Columns;
        CanExportFull = statement.Kind == StatementKind.Select && (o.LimitReached || o.Cancelled);
    }

    /// <summary>
    /// Exporta el resultado: lo cargado en la grilla o, con <paramref name="full"/>, re-ejecutando el último SELECT sin
    /// límite y escribiendo en streaming (sin cargar las filas en memoria).
    /// </summary>
    public async Task ExportAsync(string path, bool full, IResultExporter exporter)
    {
        if (IsRunning) return;
        var clock = Stopwatch.StartNew();
        IsRunning = true;
        _cts = new CancellationTokenSource();
        try
        {
            long written;
            if (!full || _lastSql is null || Profile is null)
            {
                var columns = _lastColumns;
                var rows = Rows.ToArray();
                written = await Task.Run(() => exporter.Write(path, columns, rows));
            }
            else
            {
                written = await ExportFullAsync(path, exporter, clock, _cts.Token);
            }
            Status = string.Format(Strings.Exported, exporter.Name, written, clock.Elapsed.TotalSeconds, path);
        }
        catch (OperationCanceledException)
        {
            Status = Strings.ExportCancelled;
        }
        catch (Exception ex)
        {
            Status = string.Format(Strings.ExportFailed, ex.Message);
        }
        finally
        {
            IsRunning = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    public Task ExportCsvAsync(string path, bool full, CsvOptions? options = null) =>
        ExportAsync(path, full, new CsvExporter(options ?? CsvOptions.ExcelAr));

    private async Task<long> ExportFullAsync(string path, IResultExporter exporter, Stopwatch clock, CancellationToken ct)
    {
        var session = await EnsureSessionAsync(Profile!, ct);
        var channel = Channel.CreateBounded<object[][]>(new BoundedChannelOptions(64) { SingleReader = true, SingleWriter = true });
        var columnsReady = new TaskCompletionSource<ColumnInfo[]>(TaskCreationOptions.RunContinuationsAsynchronously);

        // En paralelo y con otra conexión se cuentan las filas, para mostrar "N de M (x %)" y el tiempo que falta.
        long total = -1;
        if (_lastStatement?.Kind == StatementKind.Select && _owner.ProfileStore.GetPassword(Profile!.Id) is { } password)
        {
            var profile = Profile!;
            var sql = _lastSql!;
            var parameters = _lastParameters;
            _ = Task.Run(async () =>
            {
                if (await AppServices.EngineFor(profile).CountRowsAsync(profile, password, sql, ct, parameters) is { } count) Interlocked.Exchange(ref total, count);
            }, CancellationToken.None);
        }

        IEnumerable<object[]> Stream()
        {
            long read = 0;
            foreach (var batch in channel.Reader.ReadAllAsync(CancellationToken.None).ToBlockingEnumerable())
            {
                foreach (var row in batch) yield return row;
                read += batch.Length;
                if (read % 50_000 < batch.Length)
                {
                    var n = read;
                    var of = Interlocked.Read(ref total);
                    var elapsed = clock.Elapsed.TotalSeconds;
                    var text = of > 0
                        ? string.Format(Strings.ExportingOf, n, of, Math.Min(1.0, (double)n / of), elapsed, Math.Max(0, elapsed * (of - n) / n))
                        : string.Format(Strings.Exporting, n, elapsed);
                    Dispatcher.UIThread.Post(() => Status = text);
                }
            }
        }

        var writer = Task.Run(async () =>
        {
            var columns = await columnsReady.Task;
            return exporter.Write(path, columns, Stream());
        });
        var outcome = await Task.Run(() => session.ExecuteAsync(_lastSql!, _lastStatement!, new ExecuteOptions(MaxRows: int.MaxValue, Parameters: _lastParameters),
            cols => columnsReady.TrySetResult(cols), channel.Writer, ct));
        columnsReady.TrySetResult(_lastColumns); // por si la consulta falló antes de devolver columnas
        var written = await writer;
        if (outcome.Cancelled) throw new OperationCanceledException();
        if (outcome.Error is not null) throw new InvalidOperationException(outcome.Error);
        return written;
    }

    /// <summary>Junta lotes y los aplica en el hilo de UI de a hasta 5.000 filas, esperando a la UI (contrapresión).</summary>
    private async Task PumpToUiAsync(ChannelReader<object[][]> reader, Stopwatch clock)
    {
        var chunk = new List<object[]>(UiChunkRows);
        while (await reader.WaitToReadAsync())
        {
            while (chunk.Count < UiChunkRows && reader.TryRead(out var batch)) chunk.AddRange(batch);
            var toAdd = chunk.ToArray();
            chunk.Clear();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Rows.AddRange(toAdd);
                Status = string.Format(Strings.Receiving, Rows.Count, clock.Elapsed.TotalSeconds);
            }, DispatcherPriority.Background);
        }
    }

    internal static string FormatStats(QueryOutcome o)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Format(Strings.StatsTimes, o.PrepareTime.TotalMilliseconds, o.FirstRowTime?.TotalMilliseconds, o.TotalTime.TotalSeconds));
        var affected = o.RecordsAffected >= 0 ? o.RecordsAffected.ToString("N0") : "-";
        sb.AppendLine(o.Fetches is { } fetches
            ? string.Format(Strings.StatsCounts, o.RowsFetched, affected, fetches, o.PageReads ?? 0, o.PageWrites ?? 0)
            : string.Format(Strings.StatsCountsNoTotals, o.RowsFetched, affected));
        // Sin las estadísticas del servidor la sentencia corrió igual; se avisa por qué faltan los números (D-124).
        if (o.ServerStatsMissing) sb.AppendLine(Strings.StatsServerMissing);
        if (o.CancelLatency is TimeSpan lat) sb.AppendLine(string.Format(Strings.StatsCancelLatency, lat.TotalMilliseconds));
        // Un motor que no mide las lecturas por tabla no muestra la sección (no hay nada que leer más tarde).
        if (!o.MeasuresTableReads) return sb.ToString();
        sb.AppendLine();
        sb.AppendLine(Strings.StatsReadsByTable);
        foreach (var r in o.Reads)
            sb.AppendLine(string.Format(Strings.StatsTableLine, r.Table, r.Indexed, r.NonIndexed) + (r.NonIndexed > 0 ? Strings.StatsSequentialRead : ""));
        if (o.Reads.Count == 0) sb.AppendLine(Strings.StatsNoData);
        return sb.ToString();
    }

    public virtual async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_session is not null) await _session.DisposeAsync(); // con transacción abierta: rollback
        _session = null;
        if (_data is not null) await _data.DisposeAsync();
    }
}

/// <summary>Una fila de la pestaña Dependencias.</summary>
public sealed record DependencyRow(DbDependency Dependency)
{
    public MaterialIconKind Icon => DatabaseTreeViewModel.IconFor(Dependency.Kind);
    public string Caption => $"{DbObjectKinds.Singular(Dependency.Kind)} {Dependency.Name}";
    public string? Detail => Dependency.Detail;
}

/// <summary>Fila de la lista de dependencias: un encabezado de tipo («Procedimientos (167)») o un objeto.</summary>
public sealed record DependencyListItem(bool IsHeader, MaterialIconKind Icon, string Caption, string? Detail, DependencyRow? Row)
{
    public Avalonia.Media.FontWeight Weight => IsHeader ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal;
    public double Indent => IsHeader ? 0 : 20;

    public static bool Matches(DependencyRow row, string filter)
    {
        var f = filter.Trim();
        return f.Length == 0
               || row.Dependency.Name.Contains(f, StringComparison.OrdinalIgnoreCase)
               || (row.Dependency.Detail?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    public static IReadOnlyList<DependencyListItem> Build(IReadOnlyList<DependencyRow> rows, string filter)
    {
        var items = new List<DependencyListItem>();
        foreach (var group in rows.Where(r => Matches(r, filter)).GroupBy(r => r.Dependency.Kind).OrderBy(g => g.Key))
        {
            var count = group.Count();
            items.Add(new DependencyListItem(true, DatabaseTreeViewModel.IconFor(group.Key), $"{DbObjectKinds.Label(group.Key)} ({count:N0})", null, null));
            items.AddRange(group.Select(r => new DependencyListItem(false, r.Icon, r.Dependency.Name, r.Detail, r)));
        }
        return items;
    }
}
