using System.Runtime.ExceptionServices;
using DbStudio.Firebird;
using DbStudio.Firebird.Tests;
using FirebirdSql.Data.FirebirdClient;

namespace FbStudio.App.Tests;

/// <summary>Borra lo que creó una prueba en el Firebird de Docker (la base es compartida y otras pruebas cuentan sus objetos).</summary>
internal static class TestDdl
{
    /// <summary>Lo que espera un DROP a que el servidor suelte el objeto.</summary>
    public static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// DROP en una transacción que espera el bloqueo (hasta <see cref="LockTimeout"/>), no NO WAIT. Recién modificada,
    /// el recolector de basura del servidor tiene tomada la tabla; si a la vez otra conexión lee MON$, la vuelve a tomar
    /// enseguida, y un DROP sin espera choca en cada intento («object TABLE … is in use») aunque se reintente durante
    /// 10 s. Esperando, el pedido queda en la cola del bloqueo y entra en cuanto el servidor la suelta.
    /// Si el objeto no existe (una prueba que falló antes de crearlo), no hace nada.
    /// </summary>
    public static async Task DropAsync(FirebirdFixture fb, string kind, string name)
    {
        await using var c = FbConnectionFactory.Create(fb.Profile, fb.Password, "test");
        await c.OpenAsync();
        await using var tx = await c.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Write | FbTransactionBehavior.ReadCommitted
                                  | FbTransactionBehavior.RecVersion | FbTransactionBehavior.Wait,
            WaitTimeout = LockTimeout,
        });
        try
        {
            await using (var cmd = new FbCommand($"DROP {kind} {name}", c, tx)) await cmd.ExecuteNonQueryAsync();
            await tx.CommitAsync();
        }
        catch (FbException ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)
                                     || ex.Message.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
        {
        }
    }

    /// <summary>Borra todas aunque falle una (las que quedaran les cambian los conteos a las pruebas que siguen) y después avisa.</summary>
    public static async Task DropTablesAsync(FirebirdFixture fb, IEnumerable<string> tables)
    {
        var errors = new List<Exception>();
        foreach (var table in tables)
        {
            try { await DropAsync(fb, "TABLE", table); }
            catch (FbException ex) { errors.Add(ex); }
        }
        if (errors.Count == 1) ExceptionDispatchInfo.Throw(errors[0]);
        if (errors.Count > 1) throw new AggregateException(errors);
    }
}
