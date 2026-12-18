using System.Runtime.CompilerServices;

namespace FbStudio.App.Tests;

/// <summary>Las pruebas arman la interfaz como el ejecutable de FbStudio, antes de la primera prueba.</summary>
internal static class TestComposition
{
    [ModuleInitializer]
    internal static void Register() => Composition.Register();
}
