namespace Mssql2PostgresqlMigrator.Inspection.Models;

public sealed class TableDef
{
    public required string Schema { get; init; }
    public required string Name { get; init; }
    public List<ColumnDef> Columns { get; init; } = new();
    public List<string> PrimaryKey { get; init; } = new();
    public List<ForeignKeyDef> ForeignKeys { get; init; } = new();

    public string QualifiedName => $"{Schema}.{Name}";
}

public sealed class ColumnDef
{
    public required string Name { get; init; }
    public required string MssqlType { get; init; }
    public int? MaxLength { get; init; }
    public int? Precision { get; init; }
    public int? Scale { get; init; }
    public bool IsNullable { get; init; }
    public bool IsIdentity { get; init; }
    public long? IdentitySeed { get; init; }
    public long? IdentityIncrement { get; init; }
    public bool IsComputed { get; init; }
    public string? ComputedDefinition { get; init; }
    public string? DefaultDefinition { get; init; }
}

public sealed class ForeignKeyDef
{
    public required string Name { get; init; }
    public required string ReferencedSchema { get; init; }
    public required string ReferencedTable { get; init; }
    public List<string> Columns { get; init; } = new();
    public List<string> ReferencedColumns { get; init; } = new();
    public string OnDelete { get; init; } = "NO ACTION";
    public string OnUpdate { get; init; } = "NO ACTION";
}
