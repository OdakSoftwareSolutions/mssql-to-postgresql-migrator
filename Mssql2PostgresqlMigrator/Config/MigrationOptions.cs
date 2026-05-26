namespace Mssql2PostgresqlMigrator.Config;

public enum MigrationMode
{
    SchemaOnly,
    DataOnly,
    SchemaAndData
}

public sealed class MigrationOptions
{
    public string SourceConnectionString { get; set; } = string.Empty;
    public string TargetConnectionString { get; set; } = string.Empty;
    public bool DropTargetPublicSchema { get; set; }
    public int CommandTimeoutSeconds { get; set; } = 600;

    public MigrationMode Mode { get; set; } = MigrationMode.SchemaAndData;

    /// <summary>
    /// IANA timezone (e.g. "Europe/Istanbul", "UTC") to apply to MSSQL zone-less datetime
    /// columns (datetime/datetime2/smalldatetime) when migrating. Null means no TZ — values
    /// land in PostgreSQL "timestamp without time zone" unchanged.
    /// </summary>
    public string? DatetimeTimezone { get; set; }
}
