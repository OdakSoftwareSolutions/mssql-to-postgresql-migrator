using Microsoft.Extensions.Logging;
using Mssql2PostgresqlMigrator.Inspection.Models;
using Mssql2PostgresqlMigrator.Schema;
using Npgsql;
using Spectre.Console;

namespace Mssql2PostgresqlMigrator.Data;

public sealed class SequenceResetter
{
    private readonly string _targetConnectionString;
    private readonly ILogger<SequenceResetter> _log;

    public SequenceResetter(string targetConnectionString, ILogger<SequenceResetter> log)
    {
        _targetConnectionString = targetConnectionString;
        _log = log;
    }

    public void ResetAll(List<TableDef> tables)
    {
        using var conn = new NpgsqlConnection(_targetConnectionString);
        conn.Open();

        foreach (var t in tables)
        {
            foreach (var c in t.Columns.Where(c => c.IsIdentity))
            {
                var sql = $@"
                    SELECT setval(
                        pg_get_serial_sequence('{t.Name.ToLowerInvariant()}', '{c.Name.ToLowerInvariant()}'),
                        COALESCE((SELECT MAX({PgIdentifier.Quote(c.Name)}) FROM {PgIdentifier.Quote(t.Name)}), 1),
                        (SELECT MAX({PgIdentifier.Quote(c.Name)}) FROM {PgIdentifier.Quote(t.Name)}) IS NOT NULL
                    )";
                try
                {
                    using var cmd = new NpgsqlCommand(sql, conn);
                    cmd.ExecuteScalar();
                    AnsiConsole.MarkupLine($"  [green]✓[/] sequence reset for [cyan]{Markup.Escape(t.Name.ToLowerInvariant())}.{Markup.Escape(c.Name.ToLowerInvariant())}[/]");
                    _log.LogInformation("Reset sequence for {Table}.{Column}", t.Name, c.Name);
                }
                catch (Exception ex)
                {
                    AnsiConsole.MarkupLine($"  [yellow]![/] could not reset sequence for {Markup.Escape(t.Name)}.{Markup.Escape(c.Name)}: {Markup.Escape(ex.Message)}");
                    _log.LogWarning(ex, "Could not reset sequence for {Table}.{Column}", t.Name, c.Name);
                }
            }
        }
    }
}
