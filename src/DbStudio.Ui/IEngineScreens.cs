using Avalonia.Controls;
using DbStudio.Core.Metadata;
using DbStudio.Core.Profiles;
using DbStudio.Core.Sql;
using DbStudio.Ui.ViewModels;
using DbStudio.Ui.Views;
using DbStudio.Workspace;
using Material.Icons;

namespace DbStudio.Ui;

/// <summary>
/// Las pantallas propias de un motor (en Firebird: monitoreo, trace, estadísticas, mantenimiento, usuarios y permisos y
/// datos del servidor): dónde se abren (menú Herramientas y menú del árbol), qué vista lleva cada pestaña, qué hacen F9 y
/// F1 en ellas y qué se anota de las órdenes de cliente de un script. El ejecutable registra las de su motor con
/// <see cref="AppServices.Register"/>.
/// </summary>
public interface IEngineScreens
{
    /// <summary>Las entradas del menú Herramientas, en orden; cada una va antes de una entrada común.</summary>
    IReadOnlyList<EngineMenuEntry> ToolsMenu { get; }

    /// <summary>Lo que agrega el motor al menú de una base en el árbol.</summary>
    EngineDatabaseMenu DatabaseMenu(MainWindow window, MainWindowViewModel vm, ConnectionProfile profile);

    /// <summary>Lo que agrega el motor al menú de un objeto del árbol, antes de «Insertar nombre».</summary>
    IReadOnlyList<Control> ObjectMenu(MainWindowViewModel vm, TreeNode node, DbObject obj);

    /// <summary>La vista de una pestaña del motor; null si la pestaña no es del motor.</summary>
    Control? ViewFor(EditorTabViewModel tab);

    /// <summary>El capítulo del manual de una pestaña del motor (F1); null si no es del motor.</summary>
    string? ManualChapter(EditorTabViewModel tab);

    /// <summary>Lo que hacen F9 y Ctrl+Enter en una pestaña del motor (refrescar, leer de nuevo o nada); null si no es del motor.</summary>
    Task? Run(EditorTabViewModel tab);

    /// <summary>Engancha a la ventana los diálogos que piden las pestañas del motor (al recibir su ViewModel).</summary>
    void Attach(MainWindow window, MainWindowViewModel vm);

    /// <summary>El renglón del registro de un script para una orden de cliente (D-120): qué hace FbStudio con ella.</summary>
    /// <param name="bail">Para SET BAIL: si desde ahí el script se detiene ante un error.</param>
    string ClientCommandNote(IsqlCommand command, ConnectionProfile profile, bool bail);

    /// <summary>Lo que se avisa al ejecutar sola una orden de cliente (F9 con una sentencia, Ctrl+Enter): no va al servidor.</summary>
    string ClientCommandAlone(IsqlCommand command, ConnectionProfile profile);

    /// <summary>Lo del motor en el diálogo de registros: el puerto, cómo se nombra la base, el cifrado y el juego de caracteres.</summary>
    ConnectionForm ConnectionForm { get; }

    /// <summary>
    /// Las pestañas propias del motor en Opciones, después de las comunes (en PgWorks, las rutas de pg_dump y
    /// pg_restore). Se arman cada vez que se abre la ventana, con las opciones de ese momento; de fábrica, ninguna.
    /// </summary>
    IReadOnlyList<EngineOptionsPage> OptionsPages(AppSettings current) => [];
}

/// <summary>Una pestaña del motor en Opciones: su título, lo que muestra y lo que guarda con «Aceptar» (con «Cancelar», nada).</summary>
/// <param name="Apply">Recibe las opciones como quedaron en las pestañas comunes y devuelve las mismas con lo de esta pestaña.</param>
public sealed record EngineOptionsPage(string Header, Control Content, Func<AppSettings, AppSettings> Apply);

/// <summary>
/// Lo que cambia de un motor a otro en el diálogo de registros. El perfil guardado es el mismo: el cifrado va en
/// <see cref="ConnectionProfile.WireCrypt"/>, que cada motor interpreta a su manera (en PostgreSQL, el modo SSL).
/// </summary>
/// <param name="DefaultPort">El puerto de un registro nuevo.</param>
/// <param name="HostPlaceholder">El ejemplo gris del servidor.</param>
/// <param name="DatabaseLabel">Cómo se llama la base («Base (alias o ruta)» en Firebird).</param>
/// <param name="HasCharset">Si el registro elige el juego de caracteres de la conexión.</param>
/// <param name="EncryptionLabel">Cómo se llama el cifrado de la conexión.</param>
/// <param name="EncryptionModes">Los modos de cifrado, en el orden de la lista, con su nombre.</param>
/// <param name="ProductionRequiresEncryption">El aviso al elegir Producción, cuando el cifrado pasa a obligatorio.</param>
public sealed record ConnectionForm(
    int DefaultPort,
    string HostPlaceholder,
    string DatabaseLabel,
    bool HasCharset,
    string EncryptionLabel,
    IReadOnlyList<(WireCryptMode Mode, string Label)> EncryptionModes,
    string ProductionRequiresEncryption)
{
    /// <summary>El nombre de un modo de cifrado en la lista.</summary>
    public string Label(WireCryptMode mode) => EncryptionModes.FirstOrDefault(m => m.Mode == mode).Label ?? mode.ToString();
}

/// <summary>Una entrada del menú Herramientas que abre una pantalla del motor.</summary>
/// <param name="Name">El nombre del control («MenuMonitor»).</param>
/// <param name="Before">El nombre de la entrada común antes de la que va («MenuOpenDiagram»).</param>
/// <param name="Open">Abre la pantalla con la base elegida en el árbol; sin ella, null (la pantalla usa la de la pestaña).</param>
public sealed record EngineMenuEntry(string Name, string Header, MaterialIconKind Icon, string Before, Action<MainWindowViewModel, ConnectionProfile?> Open);

/// <summary>
/// Las entradas del motor en el menú de una base del árbol: en el grupo Herramientas, las que van antes de las comunes
/// (Áreas, Abrir diagrama) y las que van después, y los grupos propios, que siguen a Herramientas.
/// </summary>
public sealed record EngineDatabaseMenu(IReadOnlyList<Control> ToolsFirst, IReadOnlyList<Control> ToolsLast, IReadOnlyList<Control> Groups);
