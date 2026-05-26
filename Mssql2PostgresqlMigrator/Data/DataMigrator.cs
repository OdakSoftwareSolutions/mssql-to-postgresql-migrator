using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Mssql2PostgresqlMigrator.Inspection.Models;
using Mssql2PostgresqlMigrator.Mapping;
using Mssql2PostgresqlMigrator.Schema;
using Npgsql;
using Spectre.Console;

namespace Mssql2PostgresqlMigrator.Data;

public sealed class DataMigrator
{
    private readonly string _sourceConnectionString;
    private readonly string _targetConnectionString;
    private readonly string? _datetimeTimezone;
    private readonly TimeZoneInfo? _datetimeTz;
    private readonly ILogger<DataMigrator> _log;

    public DataMigrator(string sourceConnectionString, string targetConnectionString,
        string? datetimeTimezone, ILogger<DataMigrator> log)
    {
        _sourceConnectionString = sourceConnectionString;
        _targetConnectionString = targetConnectionString;
        _datetimeTimezone = datetimeTimezone;
        _datetimeTz = datetimeTimezone is null ? null : TimeZoneInfo.FindSystemTimeZoneById(datetimeTimezone);
        _log = log;
    }

    public void Migrate(List<TableDef> tables)
    {
        using var src = new SqlConnection(_sourceConnectionString);
        src.Open();
        using var dst = new NpgsqlConnection(_targetConnectionString);
        dst.Open();

        int i = 0;
        foreach (var t in tables)
        {
            i++;
            AnsiConsole.MarkupLine($"  [grey]({i}/{tables.Count})[/] [cyan]{Markup.Escape(t.Name.ToLowerInvariant())}[/] starting...");
            MigrateTable(t, src, dst);
        }
    }

    private void MigrateTable(TableDef t, SqlConnection src, NpgsqlConnection dst)
    {
        var columns = t.Columns.Where(MssqlToPgTypeMapper.IsSupported).Where(c => !c.IsComputed).ToList();
        if (columns.Count == 0)
        {
            _log.LogWarning("Skipping {Table}: no migratable columns", t.QualifiedName);
            return;
        }

        var srcColList = string.Join(", ", columns.Select(c => $"[{c.Name}]"));
        var srcQuery = $"SELECT {srcColList} FROM [{t.Schema}].[{t.Name}]";

        var dstColList = string.Join(", ", columns.Select(c => PgIdentifier.Quote(c.Name)));
        var copyCmd = $"COPY {PgIdentifier.Quote(t.Name)} ({dstColList}) FROM STDIN (FORMAT BINARY)";

        var pgTypes = columns.Select(c => MssqlToPgTypeMapper.Map(c, _datetimeTimezone)).ToArray();

        long rowCount = 0;
        const int progressEvery = 10_000;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using (var cmd = new SqlCommand(srcQuery, src) { CommandTimeout = 0 })
        using (var reader = cmd.ExecuteReader(System.Data.CommandBehavior.SequentialAccess))
        using (var writer = dst.BeginBinaryImport(copyCmd))
        {
            while (reader.Read())
            {
                writer.StartRow();
                for (int i = 0; i < columns.Count; i++)
                {
                    var raw = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    var converted = ValueConverter.Convert(raw, columns[i], pgTypes[i].NpgsqlType, _datetimeTz);
                    if (converted is DBNull) writer.WriteNull();
                    else writer.Write(converted, pgTypes[i].NpgsqlType);
                }
                rowCount++;
                if (rowCount % progressEvery == 0)
                {
                    AnsiConsole.MarkupLine($"      [grey]...{rowCount:N0} rows ({sw.Elapsed.TotalSeconds:F1}s)[/]");
                }
            }
            writer.Complete();
        }
        sw.Stop();

        AnsiConsole.MarkupLine($"      [green]✓[/] {rowCount:N0} rows in {sw.Elapsed.TotalSeconds:F1}s");
        _log.LogInformation("Migrated {Rows} rows for {Table} in {Seconds:F1}s", rowCount, t.QualifiedName, sw.Elapsed.TotalSeconds);
    }
}
