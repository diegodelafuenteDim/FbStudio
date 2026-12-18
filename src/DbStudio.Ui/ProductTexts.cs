using System.Globalization;
using System.Reflection;
using System.Resources;

namespace DbStudio.Ui;

/// <summary>
/// Los textos de la interfaz común con el nombre del producto. Los textos comunes (Strings de la interfaz y CoreStrings
/// del núcleo) nombran a FbStudio («Acerca de FbStudio…», «Registros de FbStudio»); otro producto los ve con su nombre,
/// y con sus propios textos donde trae uno con la misma clave (<see cref="ProductInfo.Texts"/>: el lema y el aviso de
/// marca de «Acerca de», y los que nombran a Firebird). FbStudio, sin textos propios, los ve tal cual: no se toca nada.
/// </summary>
/// <remarks>
/// Las clases de textos las genera MSBuild desde el .resx y leen todo por su ResourceManager, que guardan en el campo
/// estático «resourceMan». Se cambia ese ResourceManager por uno que pregunta primero al producto: así sirven igual los
/// textos que se leen en el código y los del XAML ({x:Static res:Strings.…}), sin tocar cada lugar que los usa.
/// </remarks>
public static class ProductTexts
{
    /// <summary>El nombre con que los textos comunes nombran al producto.</summary>
    public const string CommonName = "FbStudio";

    /// <summary>Las clases de textos comunes que pueden nombrar al producto.</summary>
    private static readonly Type[] Common = [typeof(Resources.Strings), typeof(Core.Resources.CoreStrings)];

    /// <summary>Lo llama <see cref="AppInfo.Register"/>. Con el nombre de siempre y sin textos propios, no cambia nada.</summary>
    public static void Apply(ProductInfo product)
    {
        if (product.Name == CommonName && product.Texts is null) return;
        foreach (var type in Common)
        {
            var field = type.GetField("resourceMan", BindingFlags.NonPublic | BindingFlags.Static)
                        ?? throw new InvalidOperationException($"{type.Name} no tiene el campo resourceMan: cambió el código que genera MSBuild.");
            var common = (ResourceManager)type.GetProperty("ResourceManager", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            if (common is ProductResourceManager already) common = already.Common;
            field.SetValue(null, new ProductResourceManager(common, product.Texts, product.Name));
        }
    }

    /// <summary>Un texto común como lo ve el producto: el suyo si trae uno con esa clave; si no, el común con su nombre.</summary>
    internal sealed class ProductResourceManager(ResourceManager common, ResourceManager? own, string product) : ResourceManager
    {
        public ResourceManager Common { get; } = common;

        public override string? GetString(string name) => GetString(name, null);

        public override string? GetString(string name, CultureInfo? culture) =>
            own?.GetString(name, culture) ?? Common.GetString(name, culture)?.Replace(CommonName, product, StringComparison.Ordinal);

        public override object? GetObject(string name) => GetObject(name, null);

        public override object? GetObject(string name, CultureInfo? culture) =>
            Common.GetObject(name, culture) is string ? GetString(name, culture) : Common.GetObject(name, culture);

        public override ResourceSet? GetResourceSet(CultureInfo culture, bool createIfNotExists, bool tryParents) =>
            Common.GetResourceSet(culture, createIfNotExists, tryParents);
    }
}
