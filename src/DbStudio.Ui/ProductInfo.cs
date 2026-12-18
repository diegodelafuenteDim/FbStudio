using System.Reflection;
using System.Resources;

namespace DbStudio.Ui;

/// <summary>
/// Lo que es propio de cada producto armado sobre la interfaz común: el nombre, el autor, el repositorio, los componentes
/// de terceros que van con él y el ensamblado del ejecutable. Ese ensamblado trae la versión, el registro de cambios
/// («&lt;Nombre&gt;.CHANGELOG.md»), el manual («&lt;Nombre&gt;.manual.*») y los íconos. El ejecutable lo registra al
/// arrancar con <see cref="AppInfo.Register"/>. El nombre también da la carpeta de los archivos del usuario
/// (%APPDATA%\&lt;Nombre&gt;) y el del llavero.
/// </summary>
/// <param name="RepositoryUrl">El repositorio público, con sus pedidos y su licencia; null si todavía no tiene (no se muestran esos enlaces).</param>
/// <param name="WindowIcon">El ícono de todas las ventanas (avares://…/fbstudio.ico).</param>
/// <param name="Logo">La imagen de «Acerca de» y de las novedades (avares://…/fbstudio.png).</param>
/// <param name="Texts">
/// Los textos propios del producto: reemplazan a los de la interfaz común con la misma clave (el lema y el aviso de marca
/// de «Acerca de», y los que nombran al motor). Los textos comunes que nombran a FbStudio dicen el nombre del producto
/// (<see cref="ProductTexts"/>). null: los textos comunes tal cual.
/// </param>
public sealed record ProductInfo(
    string Name,
    string Author,
    string Year,
    string? RepositoryUrl,
    IReadOnlyList<(string Name, string License)> ThirdParty,
    Assembly Assembly,
    Uri WindowIcon,
    Uri Logo,
    ResourceManager? Texts = null);
