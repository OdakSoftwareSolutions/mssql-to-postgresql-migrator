using Microsoft.Data.SqlClient;
using Mssql2PostgresqlMigrator.Inspection.Models;
using Spectre.Console;

namespace Mssql2PostgresqlMigrator.Inspection;

public sealed class MssqlSchemaInspector
{
    private readonly string _connectionString;

    public MssqlSchemaInspector(string connectionString)
    {
        _connectionString = connectionString;
    }

    public List<TableDef> Inspect()
    {
        using var conn = new SqlConnection(_connectionString);
        conn.Open();

        AnsiConsole.MarkupLine("  [grey]→ Loading tables...[/]");
        var tables = LoadTables(conn);
        AnsiConsole.MarkupLine($"    [green]✓[/] {tables.Count} tables");

        var tableLookup = tables.ToDictionary(t => (t.Schema, t.Name));

        AnsiConsole.MarkupLine("  [grey]→ Loading columns...[/]");
        LoadColumns(conn, tableLookup);
        AnsiConsole.MarkupLine($"    [green]✓[/] {tables.Sum(t => t.Columns.Count)} columns");

        AnsiConsole.MarkupLine("  [grey]→ Loading primary keys...[/]");
        LoadPrimaryKeys(conn, tableLookup);
        AnsiConsole.MarkupLine($"    [green]✓[/] {tables.Count(t => t.PrimaryKey.Count > 0)} primary keys");

        AnsiConsole.MarkupLine("  [grey]→ Loading foreign keys...[/]");
        LoadForeignKeys(conn, tableLookup);
        AnsiConsole.MarkupLine($"    [green]✓[/] {tables.Sum(t => t.ForeignKeys.Count)} foreign keys");

        return tables;
    }

    private static List<TableDef> LoadTables(SqlConnection conn)
    {
        const string sql = @"
            SELECT s.name AS schema_name, t.name AS table_name
            FROM sys.tables t
            INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
            WHERE t.is_ms_shipped = 0
            ORDER BY s.name, t.name";

        var result = new List<TableDef>();
        using var cmd = new SqlCommand(sql, conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            result.Add(new TableDef
            {
                Schema = r.GetString(0),
                Name = r.GetString(1)
            });
        }
        return result;
    }

    private static void LoadColumns(SqlConnection conn, Dictionary<(string, string), TableDef> lookup)
    {
        const string sql = @"
            SELECT
                s.name AS schema_name,
                t.name AS table_name,
                c.name AS column_name,
                ty.name AS type_name,
                c.max_length,
                c.precision,
                c.scale,
                c.is_nullable,
                c.is_identity,
                ic.seed_value,
                ic.increment_value,
                c.is_computed,
                cc.definition AS computed_definition,
                dc.definition AS default_definition,
                c.column_id
            FROM sys.columns c
            INNER JOIN sys.tables t ON c.object_id = t.object_id
            INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
            INNER JOIN sys.types ty ON c.user_type_id = ty.user_type_id
            LEFT JOIN sys.identity_columns ic ON ic.object_id = c.object_id AND ic.column_id = c.column_id
            LEFT JOIN sys.computed_columns cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id
            LEFT JOIN sys.default_constraints dc ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id
            WHERE t.is_ms_shipped = 0
            ORDER BY s.name, t.name, c.column_id";

        using var cmd = new SqlCommand(sql, conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var key = (r.GetString(0), r.GetString(1));
            if (!lookup.TryGetValue(key, out var table)) continue;

            var typeName = r.GetString(3);
            short maxLen = r.GetInt16(4);
            int? maxLength = maxLen == -1 ? -1 : maxLen;
            // For nchar/nvarchar, max_length is bytes; convert to characters.
            if (maxLength.HasValue && maxLength.Value > 0 &&
                (typeName.Equals("nvarchar", StringComparison.OrdinalIgnoreCase) ||
                 typeName.Equals("nchar", StringComparison.OrdinalIgnoreCase)))
            {
                maxLength /= 2;
            }

            table.Columns.Add(new ColumnDef
            {
                Name = r.GetString(2),
                MssqlType = typeName,
                MaxLength = maxLength,
                Precision = r.GetByte(5),
                Scale = r.GetByte(6),
                IsNullable = r.GetBoolean(7),
                IsIdentity = r.GetBoolean(8),
                IdentitySeed = r.IsDBNull(9) ? null : Convert.ToInt64(r.GetValue(9)),
                IdentityIncrement = r.IsDBNull(10) ? null : Convert.ToInt64(r.GetValue(10)),
                IsComputed = r.GetBoolean(11),
                ComputedDefinition = r.IsDBNull(12) ? null : r.GetString(12),
                DefaultDefinition = r.IsDBNull(13) ? null : r.GetString(13)
            });
        }
    }

    private static void LoadPrimaryKeys(SqlConnection conn, Dictionary<(string, string), TableDef> lookup)
    {
        const string sql = @"
            SELECT
                s.name AS schema_name,
                t.name AS table_name,
                c.name AS column_name,
                ic.key_ordinal
            FROM sys.indexes i
            INNER JOIN sys.index_columns ic ON i.object_id = ic.object_id AND i.index_id = ic.index_id
            INNER JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            INNER JOIN sys.tables t ON i.object_id = t.object_id
            INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
            WHERE i.is_primary_key = 1
            ORDER BY s.name, t.name, ic.key_ordinal";

        using var cmd = new SqlCommand(sql, conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var key = (r.GetString(0), r.GetString(1));
            if (!lookup.TryGetValue(key, out var table)) continue;
            table.PrimaryKey.Add(r.GetString(2));
        }
    }

    private static void LoadForeignKeys(SqlConnection conn, Dictionary<(string, string), TableDef> lookup)
    {
        const string sql = @"
            SELECT
                fk.name AS fk_name,
                sp.name AS parent_schema,
                tp.name AS parent_table,
                cp.name AS parent_column,
                sr.name AS ref_schema,
                tr.name AS ref_table,
                cr.name AS ref_column,
                fkc.constraint_column_id,
                fk.delete_referential_action_desc,
                fk.update_referential_action_desc
            FROM sys.foreign_keys fk
            INNER JOIN sys.foreign_key_columns fkc ON fk.object_id = fkc.constraint_object_id
            INNER JOIN sys.tables tp ON fk.parent_object_id = tp.object_id
            INNER JOIN sys.schemas sp ON tp.schema_id = sp.schema_id
            INNER JOIN sys.columns cp ON cp.object_id = fkc.parent_object_id AND cp.column_id = fkc.parent_column_id
            INNER JOIN sys.tables tr ON fk.referenced_object_id = tr.object_id
            INNER JOIN sys.schemas sr ON tr.schema_id = sr.schema_id
            INNER JOIN sys.columns cr ON cr.object_id = fkc.referenced_object_id AND cr.column_id = fkc.referenced_column_id
            ORDER BY fk.name, fkc.constraint_column_id";

        using var cmd = new SqlCommand(sql, conn);
        using var r = cmd.ExecuteReader();

        ForeignKeyDef? current = null;
        string? currentName = null;
        (string, string)? currentParentKey = null;

        while (r.Read())
        {
            var fkName = r.GetString(0);
            var parentKey = (r.GetString(1), r.GetString(2));

            if (currentName != fkName)
            {
                if (current != null && currentParentKey.HasValue && lookup.TryGetValue(currentParentKey.Value, out var prevTable))
                {
                    prevTable.ForeignKeys.Add(current);
                }
                current = new ForeignKeyDef
                {
                    Name = fkName,
                    ReferencedSchema = r.GetString(4),
                    ReferencedTable = r.GetString(5),
                    OnDelete = NormalizeAction(r.GetString(8)),
                    OnUpdate = NormalizeAction(r.GetString(9))
                };
                currentName = fkName;
                currentParentKey = parentKey;
            }

            current!.Columns.Add(r.GetString(3));
            current.ReferencedColumns.Add(r.GetString(6));
        }

        if (current != null && currentParentKey.HasValue && lookup.TryGetValue(currentParentKey.Value, out var lastTable))
        {
            lastTable.ForeignKeys.Add(current);
        }
    }

    private static string NormalizeAction(string desc) => desc.Replace('_', ' ');
}
