namespace DbStudio.Core.Sql;

/// <summary>Qué es una orden de isql y qué hace FbStudio con ella en un script (D-120).</summary>
public enum IsqlKind
{
    // Se interpretan.

    /// <summary>SET BAIL [ON|OFF]: desde esa línea, el script se detiene en el primer error o sigue.</summary>
    Bail,

    /// <summary>QUIT o EXIT sueltos: el script termina ahí, sin confirmar ni deshacer nada.</summary>
    End,

    // Se ignoran, con un renglón en el registro.

    /// <summary>Cambian cómo muestra isql los resultados (ECHO, LIST, HEADING, COUNT, STATS, PLAN, WIDTH…).</summary>
    Display,

    /// <summary>SET NAMES: la conexión usa el charset del registro.</summary>
    Names,

    /// <summary>SET SQL DIALECT 3: FbStudio ya trabaja en dialecto 3.</summary>
    Dialect,

    /// <summary>SET AUTODDL: FbStudio trabaja siempre como AUTODDL OFF (el DDL queda pendiente hasta el COMMIT).</summary>
    AutoDdl,

    /// <summary>SET CLIENTLIB: de los scripts que arman otras herramientas (la biblioteca cliente a usar).</summary>
    ClientLib,

    /// <summary>SHOW … y HELP: listan cosas en la consola de isql.</summary>
    Show,

    /// <summary>OUTPUT sin archivo: vuelve la salida a la pantalla.</summary>
    OutputOff,

    // Se rechazan: el script no corre.

    /// <summary>SHELL: un comando del sistema.</summary>
    Shell,

    /// <summary>INPUT: corre otro archivo.</summary>
    Input,

    /// <summary>OUTPUT con un archivo: escribe la salida ahí.</summary>
    Output,

    /// <summary>CONNECT, CREATE DATABASE o DROP DATABASE: otra base, no la de la pestaña.</summary>
    OtherDatabase,

    /// <summary>SET SQL DIALECT 1 o 2: el script se escribió para otro dialecto.</summary>
    OtherDialect,

    /// <summary>SET PLANONLY ON: isql solo prepararía las sentencias; ignorarlo las ejecutaría.</summary>
    PlanOnly,

    /// <summary>EDIT, BLOBDUMP, BLOBVIEW, COPY o ADD: interactivas o que escriben archivos.</summary>
    Interactive,
}

/// <param name="Kind">Qué orden es.</param>
/// <param name="Name">La orden con su nombre completo, en mayúsculas («SET AUTODDL» aunque diga «SET AUTO»).</param>
/// <param name="Argument">Lo que viene después, tal como se escribió («UTF8», «ON», «/db/x.sql»); "" si nada.</param>
public sealed record IsqlCommand(IsqlKind Kind, string Name, string Argument)
{
    /// <summary>Lo rechazado frena el script antes de la primera sentencia.</summary>
    public bool IsRejected => Kind >= IsqlKind.Shell;

    /// <summary>Lo ignorado no se ejecuta y queda un renglón en el registro.</summary>
    public bool IsIgnored => Kind is >= IsqlKind.Display and < IsqlKind.Shell;

    /// <summary>ON = true, OFF = false; null si no dice (SET BAIL sin argumento alterna, como en isql).</summary>
    public bool? Switch => Argument.ToUpperInvariant() switch
    {
        "ON" => true,
        "OFF" => false,
        _ => null,
    };

    /// <summary>«SET NAMES UTF8», «SHELL», «INPUT /db/x.sql».</summary>
    public string Text => Argument.Length == 0 ? Name : $"{Name} {Argument}";
}
