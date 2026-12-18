using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using DbStudio.Firebird.Tests;
using DbStudio.Firebird.Ui.Resources;
using DbStudio.Ui;
using DbStudio.Ui.Resources;
using DbStudio.Ui.ViewModels;
using DbStudio.Ui.Views;
using DbStudio.Workspace;

namespace FbStudio.App.Tests;

public partial class AppResourcesTests
{
    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex Placeholder();

    private static Dictionary<string, string> Read(CultureInfo culture) => Read(Strings.ResourceManager, culture);

    private static Dictionary<string, string> Read(System.Resources.ResourceManager manager, CultureInfo culture) =>
        manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);

    private static IEnumerable<int> Placeholders(string text) =>
        Placeholder().Matches(text).Select(m => int.Parse(m.Groups[1].Value)).Distinct().Order();

    [Fact]
    public void Los_textos_de_la_interfaz_estan_en_espanol_e_ingles_con_los_mismos_parametros()
    {
        // Los comunes (Strings, de Ui) y los de las pantallas de Firebird (FirebirdStrings, de Firebird.Ui).
        var managers = new[] { Strings.ResourceManager, FirebirdStrings.ResourceManager };
        var neutral = managers.Select(m => Read(m, CultureInfo.InvariantCulture)).ToList();
        Assert.True(neutral.Sum(t => t.Count) > 300, $"solo {neutral.Sum(t => t.Count)} textos");
        Assert.Empty(neutral[0].Keys.Intersect(neutral[1].Keys));           // cada clave en un solo archivo
        foreach (var manager in managers)
        {
            var es = Read(manager, CultureInfo.InvariantCulture);
            var en = Read(manager, CultureInfo.GetCultureInfo("en"));
            Assert.NotEmpty(es);
            Assert.Empty(es.Keys.Except(en.Keys));
            Assert.Empty(en.Keys.Except(es.Keys));
            foreach (var (key, text) in es)
            {
                Assert.False(string.IsNullOrWhiteSpace(en[key]), $"{key}: traducción vacía");
                Assert.True(Placeholders(text).SequenceEqual(Placeholders(en[key])), $"{key}: los {{n}} no coinciden entre «{text}» y «{en[key]}»");
            }
        }
    }

    [Fact]
    public void Los_ejemplos_con_nombres_quedan_como_siempre_en_FbStudio()
    {
        // Paso 4.3, punto 9: los nombres del ejemplo salen del dialecto; en Firebird, en mayúsculas como antes.
        var fb = DbStudio.Firebird.Sql.FirebirdDialect.Instance;
        string Where(CultureInfo c) =>
            string.Format(Strings.ResourceManager.GetString("DataWherePlaceholder", c)!, DbStudio.Core.Sql.SqlExample.WithStoredNames(fb, Strings.ResourceManager.GetString("DataWhereExample", c)!));
        Assert.Equal("WHERE adicional (SQL), p. ej.: FECHA >= '2026-10-01' AND ESTADO = 1 · Enter aplica", Where(CultureInfo.InvariantCulture));
        Assert.Equal("Additional WHERE (SQL), e.g.: CREATED >= '2026-10-01' AND STATUS = 1 · Enter applies", Where(CultureInfo.GetCultureInfo("en")));
        Assert.Equal("TABLA", DbStudio.Core.Sql.SqlExample.WithStoredNames(fb, Strings.ExportInsertDefaultTable));
        Assert.Equal("TABLE_NAME", DbStudio.Core.Sql.SqlExample.WithStoredNames(fb, Strings.ResourceManager.GetString("ExportInsertDefaultTable", CultureInfo.GetCultureInfo("en"))!));
    }

    [Fact]
    public void Las_teclas_de_acceso_de_los_menus_no_se_repiten_dentro_de_cada_menu_principal()
    {
        foreach (var culture in new[] { CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("en") })
        {
            var texts = Read(culture);
            string Key(string k) => texts[k] is var t && t.IndexOf('_') is var i and >= 0 ? char.ToUpperInvariant(t[i + 1]).ToString() : "";
            string[][] menus =
            [
                ["MenuDatabase", "MenuQuery", "MenuView", "MenuTools", "MenuHelp"],
                ["MenuRegister", "MenuEditRegistrations", "MenuConnect", "MenuDisconnect", "MenuExit"],
                ["MenuNewTab", "MenuCloseTab", "MenuSearchMetadata", "MenuRun", "MenuRunStatement", "MenuCancel", "MenuCommit", "MenuRollback",
                 "MenuExportCsv", "MenuExportXlsx", "MenuExportInsert"],
                ["MenuViewResults", "MenuViewPlan", "MenuViewStats", "MenuViewHistory", "MenuViewMessages"],
            ];
            foreach (var menu in menus)
            {
                var keys = menu.Select(Key).Where(k => k.Length > 0).ToList();
                Assert.True(keys.Count == keys.Distinct().Count(), $"{culture.Name}: tecla repetida en {string.Join(", ", menu.Select(m => texts[m]))}");
            }
        }
    }

    [Fact]
    public void FbStudio_lee_los_textos_comunes_sin_cambiarles_el_administrador()
    {
        // Paso 4.3, punto 10: ProductTexts no toca nada cuando el producto es FbStudio y no trae textos propios.
        Assert.Equal(typeof(System.Resources.ResourceManager), Strings.ResourceManager.GetType());
        Assert.Equal(typeof(System.Resources.ResourceManager), DbStudio.Core.Resources.CoreStrings.ResourceManager.GetType());
    }
}

/// <summary>La ventana armada en inglés (Opciones → Idioma: English, al volver a abrir).</summary>
[Collection(nameof(UiCollection))]
public sealed class LanguageTests(FirebirdFixture fb, HeadlessFixture ui) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fbstudio-lang-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public Task Con_ingles_la_ventana_y_los_mensajes_salen_en_ingles() => ui.Session.DispatchAsync(() =>
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            UiLanguage.Apply("en");
            var store = AppServices.CreateProfileStore(_folder);
            store.Upsert(fb.Profile, fb.Password);
            var vm = new MainWindowViewModel(store, AppServices.CreateHistoryStore(_folder), AppServices.CreateSettingsStore(_folder));
            var w = new MainWindow { DataContext = vm, Width = 1200, Height = 800 };
            w.Show();
            Assert.Equal("_Options…", w.FindControl<MenuItem>("MenuOptions")!.Header);
            Assert.Equal("Double-click a database in the tree to connect", vm.Banner);   // sin pestañas al abrir
            Assert.True(Avalonia.Application.Current!.TryGetResource("STRING_MENU_PASTE", null, out var paste));
            Assert.Equal("Paste", paste);                                                 // el menú de los cuadros de texto
            vm.NewQueryTab(vm.Profiles.Single());
            Assert.Equal("Query 1", vm.SelectedTab!.BaseTitle);
            Assert.StartsWith("Ready.", vm.SelectedTab.Status);
            Assert.Equal("Development", Assert.Single(vm.Tree.Rows, n => n.Kind == TreeNodeKind.Folder).Text);
            Assert.StartsWith("Development · ", vm.Banner);                  // la pestaña arranca con la única base
            w.Close();
        }
        finally
        {
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("es");
            CultureInfo.CurrentUICulture = original;
            UiLanguage.ApplyThemeLocale();
        }
    }, CancellationToken.None);

    [Fact]
    public void La_opcion_de_idioma_se_guarda_y_avisa_que_vale_al_reabrir()
    {
        var opts = new OptionsViewModel(new AppSettings());
        Assert.Equal(0, opts.LanguageIndex);                       // igual que Windows
        Assert.Equal(["Igual que Windows", "Español", "English"], opts.Languages);
        opts.LanguageIndex = 2;
        Assert.Equal("en", opts.ToSettings().Language);
        Assert.Equal(2, new OptionsViewModel(new AppSettings { Language = "en" }).LanguageIndex);
        Assert.Equal("", new AppSettings { Language = "fr" }.Normalized().Language); // un idioma que no hay vuelve a «igual que Windows»

        // El aviso de reinicio va en el idioma elegido, no en el que está usando FbStudio.
        var toEnglish = ConfirmPrompt.Restart("en", openTabs: 2);
        Assert.Equal(("Restart now", "Later", "Language change"), (toEnglish.RunText, toEnglish.CancelText, toEnglish.Title));
        Assert.Equal("The 2 open tab(s) will be closed (if any has an open transaction, you will be asked first).", toEnglish.Reasons[1]);
        var toSpanish = ConfirmPrompt.Restart("es", openTabs: 0);
        Assert.Equal(("Reiniciar ahora", "Más tarde"), (toSpanish.RunText, toSpanish.CancelText));
        Assert.Single(toSpanish.Reasons);                                     // sin pestañas no habla de cerrarlas
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Igual_que_el_sistema_es_espanol_si_el_sistema_esta_en_espanol_y_si_no_ingles()
    {
        Assert.Equal("es-AR", UiLanguage.SystemCulture(CultureInfo.GetCultureInfo("es-AR")).Name);
        Assert.Equal("es-ES", UiLanguage.SystemCulture(CultureInfo.GetCultureInfo("es-ES")).Name);
        Assert.Equal("en", UiLanguage.SystemCulture(CultureInfo.GetCultureInfo("de-DE")).Name);
        Assert.Equal("en", UiLanguage.SystemCulture(CultureInfo.GetCultureInfo("pt-BR")).Name);
        Assert.Equal("en", UiLanguage.SystemCulture(CultureInfo.InvariantCulture).Name);   // un Linux sin LANG
        Assert.Equal("es", UiLanguage.CultureFor("es").Name);
        Assert.Equal("en", UiLanguage.CultureFor("en").Name);
    }
}
