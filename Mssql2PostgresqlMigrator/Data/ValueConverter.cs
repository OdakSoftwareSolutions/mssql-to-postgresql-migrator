using Mssql2PostgresqlMigrator.Inspection.Models;
using NpgsqlTypes;

namespace Mssql2PostgresqlMigrator.Data;

public static class ValueConverter
{
    /// <summary>
    /// Convert a value read from a SqlDataReader into the .NET shape expected by Npgsql for the given target column.
    /// Returns DBNull.Value for NULLs.
    /// </summary>
    public static object Convert(object? raw, ColumnDef column, NpgsqlDbType pgType, TimeZoneInfo? sourceDatetimeTz = null)
    {
        if (raw is null || raw is DBNull) return DBNull.Value;

        return pgType switch
        {
            NpgsqlDbType.Boolean => System.Convert.ToBoolean(raw),
            NpgsqlDbType.Smallint => System.Convert.ToInt16(raw),
            NpgsqlDbType.Integer => System.Convert.ToInt32(raw),
            NpgsqlDbType.Bigint => System.Convert.ToInt64(raw),
            NpgsqlDbType.Numeric => System.Convert.ToDecimal(raw),
            NpgsqlDbType.Double => System.Convert.ToDouble(raw),
            NpgsqlDbType.Real => System.Convert.ToSingle(raw),
            NpgsqlDbType.Uuid => raw is Guid g ? g : Guid.Parse(raw.ToString()!),
            NpgsqlDbType.Bytea => raw is byte[] b ? b : Array.Empty<byte>(),
            NpgsqlDbType.Timestamp => raw is DateTime dt
                ? DateTime.SpecifyKind(dt, DateTimeKind.Unspecified)
                : System.Convert.ToDateTime(raw),
            NpgsqlDbType.TimestampTz => raw switch
            {
                DateTimeOffset dto => dto.ToUniversalTime(),
                DateTime d when sourceDatetimeTz is not null =>
                    new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(
                        DateTime.SpecifyKind(d, DateTimeKind.Unspecified), sourceDatetimeTz), TimeSpan.Zero),
                DateTime d => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)),
                _ => raw
            },
            NpgsqlDbType.Date => raw is DateTime dd ? DateOnly.FromDateTime(dd) : raw,
            NpgsqlDbType.Time => raw is TimeSpan ts ? ts : raw,
            NpgsqlDbType.Char or NpgsqlDbType.Varchar or NpgsqlDbType.Text or NpgsqlDbType.Xml
                => raw.ToString()!,
            _ => raw
        };
    }
}
