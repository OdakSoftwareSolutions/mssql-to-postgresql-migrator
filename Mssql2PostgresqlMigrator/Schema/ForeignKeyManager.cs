using Microsoft.Extensions.Logging;
using Mssql2PostgresqlMigrator.Inspection.Models;
using Npgsql;
using Spectre.Console;

namespace Mssql2PostgresqlMigrator.Schema;

public sealed class ForeignKeyManager
{
    private readonly string _targetConnectionString;
    private readonly ILogger<ForeignKeyManager> _log;

    public ForeignKeyManager(string targetConnectionString, ILogger<ForeignKeyManager> log)
    {
        _targetConnectionString = targetConnectionString;
        _log = log;
    }

    public void CreateAll(List<TableDef> tables)
    {
        using var conn = new NpgsqlConnection(_targetConnectionString);
        conn.Open();

        var allFks = tables.SelectMany(t => t.ForeignKeys.Select(fk => (Table: t, Fk: fk))).ToList();
        if (allFks.Count == 0)
        {
            AnsiConsole.MarkupLine("  [grey]No foreign keys to create.[/]");
            return;
        }

        int i = 0;
        foreach (var (t, fk) in allFks)
        {
            i++;
            var cols = string.Join(", ", fk.Columns.Select(PgIdentifier.Quote));
            var refCols = string.Join(", ", fk.ReferencedColumns.Select(PgIdentifier.Quote));
            var sql = $"ALTER TABLE {PgIdentifier.Quote(t.Name)} " +
                      $"ADD CONSTRAINT {PgIdentifier.Quote(fk.Name)} " +
                      $"FOREIGN KEY ({cols}) REFERENCES {PgIdentifier.Quote(fk.ReferencedTable)} ({refCols}) " +
                      $"ON DELETE {fk.OnDelete} ON UPDATE {fk.OnUpdate}";
            try
            {
                using var cmd = new NpgsqlCommand(sql, conn);
                cmd.ExecuteNonQuery();
                AnsiConsole.MarkupLine($"  [grey]({i}/{allFks.Count})[/] [green]✓[/] FK [cyan]{Markup.Escape(fk.Name)}[/] on {Markup.Escape(t.Name.ToLowerInvariant())}");
                _log.LogInformation("Created FK {Fk} on {Table}", fk.Name, t.Name);
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"  [grey]({i}/{allFks.Count})[/] [red]✗[/] FK [cyan]{Markup.Escape(fk.Name)}[/]: {Markup.Escape(ex.Message)}");
                _log.LogError(ex, "Failed to create FK {Fk} on {Table}", fk.Name, t.Name);
            }
        }
    }
}
