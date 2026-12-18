using DbStudio.Core.Sql;

namespace DbStudio.Core.Tests;

/// <summary>Lo que el catálogo dice de un procedimiento para llamarlo desde el árbol (Generar SQL, Ejecutar procedimiento).</summary>
public class MetadataCatalogTests
{
    [Fact]
    public void Un_procedimiento_se_lee_con_SELECT_si_devuelve_valores_y_el_motor_no_dice_que_solo_se_ejecuta()
    {
        var procedures = new (string, string?)[] { ("TURNOS_LIBRES", "FECHA"), ("DOBLE", "R"), ("ACTUALIZAR", null) };
        var catalog = new MetadataCatalog([("TURNOS", "ID")], procedures)
        {
            ExecutableProcedures = new HashSet<string>(["DOBLE"], StringComparer.OrdinalIgnoreCase),
        };

        Assert.True(catalog.IsSelectable("TURNOS_LIBRES"));
        Assert.True(catalog.IsSelectable("turnos_libres"));
        Assert.False(catalog.IsSelectable("doble"));       // devuelve un valor, pero sin SUSPEND: EXECUTE PROCEDURE
        Assert.False(catalog.IsSelectable("ACTUALIZAR"));  // no devuelve nada
        Assert.False(catalog.IsSelectable("NO_EXISTE"));

        // Sin lo que dice el motor (una base vieja), cuenta solo si devuelve valores.
        Assert.True(new MetadataCatalog([], procedures).IsSelectable("DOBLE"));
    }
}
