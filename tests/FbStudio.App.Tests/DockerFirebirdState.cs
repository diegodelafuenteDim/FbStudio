using System.Text;
using DbStudio.Firebird;
using DbStudio.Firebird.Tests;
using FirebirdSql.Data.FirebirdClient;

namespace FbStudio.App.Tests;

/// <summary>
/// Lo que pasa en el Firebird de Docker, para el mensaje de una prueba que no terminó: las conexiones de usuario que
/// siguen abiertas, sus transacciones y sus sentencias. Si hay una sentencia activa o detenida hace rato, la espera es
/// del servidor (un bloqueo, una foto de MON$); si no hay ninguna, la espera es del lado de la prueba o de la app.
/// </summary>
internal static class DockerFirebirdState
{
    public static async Task<string> DescribeAsync(TimeSpan timeout)
    {
        if (FirebirdFixture.Current is not { } fb) return "Sin el Firebird de Docker iniciado.";
        var reading = ReadAsync(fb);
        if (await Task.WhenAny(reading, Task.Delay(timeout)) != reading)
            return $"La lectura de MON$ tampoco respondió en {timeout.TotalSeconds:N0} s: el servidor está esperando algo.";
        try { return await reading; }
        catch (Exception ex) { return $"No se pudo leer MON$: {ex.Message.ReplaceLineEndings(" ")}"; }
    }

    private static async Task<string> ReadAsync(FirebirdFixture fb)
    {
        var sb = new StringBuilder();
        await using var c = FbConnectionFactory.Create(fb.Profile, fb.Password, "diagnostico");
        await c.OpenAsync();
        await using var tx = await c.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Read | FbTransactionBehavior.Concurrency | FbTransactionBehavior.NoWait,
        });
        async Task Rows(string title, string sql)
        {
            await using var cmd = new FbCommand(sql, c, tx);
            await using var r = await cmd.ExecuteReaderAsync();
            sb.AppendLine(title + ":");
            var any = false;
            while (await r.ReadAsync())
            {
                any = true;
                var values = Enumerable.Range(0, r.FieldCount)
                    .Select(i => r.IsDBNull(i) ? "NULL" : Convert.ToString(r.GetValue(i))!.Trim().ReplaceLineEndings(" "));
                sb.AppendLine("  " + string.Join(" | ", values));
            }
            if (!any) sb.AppendLine("  ninguna");
        }
        await Rows("Conexiones (id | programa | estado | segundos abierta)", """
            SELECT a.MON$ATTACHMENT_ID, a.MON$REMOTE_PROCESS, a.MON$STATE, DATEDIFF(SECOND FROM a.MON$TIMESTAMP TO CURRENT_TIMESTAMP)
            FROM MON$ATTACHMENTS a
            WHERE a.MON$SYSTEM_FLAG = 0 AND a.MON$ATTACHMENT_ID <> CURRENT_CONNECTION
            ORDER BY a.MON$ATTACHMENT_ID
            """);
        await Rows("Transacciones (id | conexión | segundos | aislamiento | solo lectura)", """
            SELECT t.MON$TRANSACTION_ID, t.MON$ATTACHMENT_ID, DATEDIFF(SECOND FROM t.MON$TIMESTAMP TO CURRENT_TIMESTAMP),
              t.MON$ISOLATION_MODE, t.MON$READ_ONLY
            FROM MON$TRANSACTIONS t JOIN MON$ATTACHMENTS a ON a.MON$ATTACHMENT_ID = t.MON$ATTACHMENT_ID
            WHERE a.MON$SYSTEM_FLAG = 0 AND t.MON$ATTACHMENT_ID <> CURRENT_CONNECTION
            """);
        await Rows("Sentencias no ociosas (conexión | estado 1=activa 2=detenida | segundos | SQL)", """
            SELECT s.MON$ATTACHMENT_ID, s.MON$STATE, DATEDIFF(SECOND FROM s.MON$TIMESTAMP TO CURRENT_TIMESTAMP),
              CAST(SUBSTRING(s.MON$SQL_TEXT FROM 1 FOR 200) AS VARCHAR(200))
            FROM MON$STATEMENTS s JOIN MON$ATTACHMENTS a ON a.MON$ATTACHMENT_ID = s.MON$ATTACHMENT_ID
            WHERE a.MON$SYSTEM_FLAG = 0 AND s.MON$ATTACHMENT_ID <> CURRENT_CONNECTION AND s.MON$STATE <> 0
            """);
        await tx.CommitAsync();
        return sb.ToString().TrimEnd();
    }
}
