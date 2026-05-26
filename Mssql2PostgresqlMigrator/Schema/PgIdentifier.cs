namespace Mssql2PostgresqlMigrator.Schema;

public static class PgIdentifier
{
    public static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
}
