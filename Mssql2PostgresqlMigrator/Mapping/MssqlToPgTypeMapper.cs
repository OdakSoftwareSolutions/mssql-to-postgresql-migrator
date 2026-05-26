using Mssql2PostgresqlMigrator.Inspection.Models;
using NpgsqlTypes;

namespace Mssql2PostgresqlMigrator.Mapping;

public sealed record PgType(string SqlType, NpgsqlDbType NpgsqlType);

public static class MssqlToPgTypeMapper
{
    /// <summary>
    /// Map MSSQL column to PostgreSQL type. When <paramref name="datetimeTimezone"/> is non-null,
    /// zone-less MSSQL datetime types are mapped to <c>timestamptz</c> (source values reinterpreted
    /// in the given TZ and stored as UTC). When null, they map to <c>timestamp</c> as before.
    /// </summary>
    public static PgType Map(ColumnDef c, string? datetimeTimezone = null)
    {
        var t = c.MssqlType.ToLowerInvariant();
        var datetimeTarget = datetimeTimezone is null
            ? new PgType("timestamp", NpgsqlDbType.Timestamp)
            : new PgType("timestamptz", NpgsqlDbType.TimestampTz);
        return t switch
        {
            "bit" => new("boolean", NpgsqlDbType.Boolean),
            "tinyint" => new("smallint", NpgsqlDbType.Smallint),
            "smallint" => new("smallint", NpgsqlDbType.Smallint),
            "int" => new("integer", NpgsqlDbType.Integer),
            "bigint" => new("bigint", NpgsqlDbType.Bigint),
            "decimal" or "numeric" => new($"numeric({c.Precision ?? 18},{c.Scale ?? 0})", NpgsqlDbType.Numeric),
            "money" or "smallmoney" => new("numeric(19,4)", NpgsqlDbType.Numeric),
            "float" => new("double precision", NpgsqlDbType.Double),
            "real" => new("real", NpgsqlDbType.Real),
            "char" => new($"char({c.MaxLength ?? 1})", NpgsqlDbType.Char),
            "nchar" => new($"char({c.MaxLength ?? 1})", NpgsqlDbType.Char),
            "varchar" => c.MaxLength == -1 ? new("text", NpgsqlDbType.Text)
                                             : new($"varchar({c.MaxLength ?? 255})", NpgsqlDbType.Varchar),
            "nvarchar" => c.MaxLength == -1 ? new("text", NpgsqlDbType.Text)
                                              : new($"varchar({c.MaxLength ?? 255})", NpgsqlDbType.Varchar),
            "text" or "ntext" => new("text", NpgsqlDbType.Text),
            "datetime" or "datetime2" or "smalldatetime" => datetimeTarget,
            "datetimeoffset" => new("timestamptz", NpgsqlDbType.TimestampTz),
            "date" => new("date", NpgsqlDbType.Date),
            "time" => new("time", NpgsqlDbType.Time),
            "uniqueidentifier" => new("uuid", NpgsqlDbType.Uuid),
            "varbinary" or "binary" or "image" or "timestamp" or "rowversion"
                => new("bytea", NpgsqlDbType.Bytea),
            "xml" => new("xml", NpgsqlDbType.Xml),
            _ => new("text", NpgsqlDbType.Text)
        };
    }

    public static bool IsSupported(ColumnDef c)
    {
        var t = c.MssqlType.ToLowerInvariant();
        return t is not ("hierarchyid" or "geography" or "geometry" or "sql_variant");
    }
}
