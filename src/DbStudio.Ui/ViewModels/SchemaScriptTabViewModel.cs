using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbStudio.Core.Metadata;
using DbStudio.Core.Profiles;
using DbStudio.Ui.Resources;
using Material.Icons;

namespace DbStudio.Ui.ViewModels;

/// <summary>
/// Pestaña «Script de la base»: lee todos los objetos en una transacción de solo lectura y arma el
/// script para recrear la base en una vacía. Se guarda o se copia; no se ejecuta sobre la misma base (crearía objetos
/// que ya existen y, siguiendo ante errores, reemplazaría procedimientos por sus firmas vacías).
/// </summary>
public sealed partial class SchemaScriptTabViewModel : EditorTabViewModel
{
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public SchemaScriptTabViewModel(MainWindowViewModel owner, ConnectionProfile profile, SchemaScriptOptions options)
        : base(owner, profile, Strings.SchemaScriptTabTitle)
    {
        Options = options;
        Status = Strings.SchemaScriptIntro;
    }

    public SchemaScriptOptions Options { get; private set; }

    /// <summary>Lo último que se leyó (con el área aplicada): de acá sale también la documentación HTML.</summary>
    public DatabaseSchema? Schema { get; private set; }

    /// <summary>La documentación de la base en HTML, de lo último que se leyó.</summary>
    public string DocumentationHtml(bool includeSources) =>
        (Profile is { } p ? AppServices.EngineFor(p) : AppServices.Engine).Scripts
            .Documentation(Schema ?? throw new InvalidOperationException("Todavía no se leyó la base."), Profile?.Name ?? "", DateTime.Now, includeSources);

    public override MaterialIconKind Icon => MaterialIconKind.ScriptTextOutline;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelGenerateCommand), nameof(OpenWithoutDatabaseCommand))]
    [NotifyPropertyChangedFor(nameof(HasScript))]
    private bool _isGenerating;

    /// <summary>«Generado a las 16:50 · 4.123 objetos».</summary>
    [ObservableProperty] private string _generatedAt = "";

    public bool HasScript => !IsGenerating && Document.TextLength > 0;

    /// <summary>La última generación (para las pruebas).</summary>
    public Task Generating { get; private set; } = Task.CompletedTask;

    public Task GenerateAsync(SchemaScriptOptions? options = null)
    {
        if (IsGenerating) return Generating;
        if (options is not null) Options = options;
        return Generating = GenerateCoreAsync();
    }

    private async Task GenerateCoreAsync()
    {
        if (_disposed || Profile is not { } profile) return;
        if (Owner.ProfileStore.GetPassword(profile.Id) is not { } password)
        {
            Status = string.Format(Strings.NoSavedPassword, profile.Name);
            return;
        }
        IsGenerating = true;
        _cts = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        var shown = Stopwatch.StartNew();
        Status = Strings.SchemaScriptReading;
        try
        {
            // Un explorador propio: la lectura puede tardar y el del árbol queda libre para lo demás.
            await using var explorer = AppServices.EngineFor(profile).CreateMetadataSource(profile, password);
            var progress = new Progress<SchemaProgress>(p =>
            {
                if (!IsGenerating || (shown.ElapsedMilliseconds < 150 && p.Done < p.Total)) return;
                shown.Restart();
                Status = string.Format(Strings.SchemaScriptProgress, p.Done, p.Total, p.Current);
            });
            var schema = await explorer.ReadSchemaAsync(Options, progress, _cts.Token);
            if (_disposed) return;
            if (Options.Area is { } areaName)
            {
                if (Owner.AreaStore.Areas(profile).FirstOrDefault(a => a.Name == areaName) is not { } area)
                {
                    Status = string.Format(Strings.SchemaScriptAreaMissing, areaName);
                    return;
                }
                schema = SchemaFilter.Only(schema, area.Name, await Owner.AreaMembersAsync(profile, area));
            }
            Schema = schema;
            var scripts = AppServices.EngineFor(profile).Scripts;
            var header = scripts.ScriptHeader(profile.Name, $"{profile.Host}:{profile.Database}", DateTime.Now, schema.Charset);
            if (schema.Area is { } areaShown)
                header += string.Format(Strings.SchemaScriptAreaHeader, Core.Sql.SqlIdentifier.OneLine(areaShown), schema.ForeignKeysOutside) + "\n";
            Document.Text = scripts.Script(schema, Options, header);
            var objects = schema.Tables.Count + schema.Views.Count + schema.Procedures.Count + schema.Functions.Count + schema.Packages.Count
                          + schema.Domains.Count + schema.Generators.Count + schema.Exceptions.Count + schema.Roles.Count
                          + schema.Tables.Sum(t => t.Triggers.Count) + schema.Views.Sum(v => v.Triggers.Count) + schema.DatabaseTriggers.Count;
            GeneratedAt = string.Format(Strings.SchemaScriptGeneratedAt, DateTime.Now, objects)
                          + (schema.Area is { } a2 ? " · " + string.Format(Strings.SchemaScriptAreaShort, a2) : "");
            Status = string.Format(Strings.SchemaScriptDone, objects, Document.LineCount, clock.Elapsed.TotalSeconds);
        }
        catch (OperationCanceledException)
        {
            Status = Strings.SchemaScriptCancelled;
        }
        catch (Exception ex)
        {
            Status = string.Format(Strings.SchemaScriptFailed, ex.Message.Split('\n', 2)[0].Trim());
        }
        finally
        {
            IsGenerating = false;
            _cts?.Dispose();
            _cts = null;
            OnPropertyChanged(nameof(HasScript));
            OpenWithoutDatabaseCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(IsGenerating))]
    private void CancelGenerate() => _cts?.Cancel();

    /// <summary>
    /// El script a una pestaña de consulta SIN base: se elige en el árbol la base vacía donde correrlo (doble clic).
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasScript))]
    private void OpenWithoutDatabase()
    {
        var tab = Owner.OpenScriptWithoutDatabase(string.Format(Strings.SchemaScriptQueryTitle, Profile?.Name), Document.Text);
        tab.Status = Strings.SchemaScriptPickTarget;
    }

    public override async ValueTask DisposeAsync()
    {
        _disposed = true;
        _cts?.Cancel();
        await base.DisposeAsync();
    }
}
