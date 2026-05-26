using Microsoft.Data.SqlClient;
using Mssql2PostgresqlMigrator.Config;
using Npgsql;
using Spectre.Console;

namespace Mssql2PostgresqlMigrator.Prompting;

public sealed class ConnectionPrompter
{
    public MigrationOptions Prompt()
    {
        AnsiConsole.Write(new Rule("[yellow]MSSQL → PostgreSQL Migrator[/]").LeftJustified());

        var opts = new MigrationOptions
        {
            SourceConnectionString = PromptMssql(),
            TargetConnectionString = PromptPostgres()
        };

        opts.Mode = PromptMigrationMode();

        if (opts.Mode != MigrationMode.DataOnly)
        {
            opts.DropTargetPublicSchema = CheckTargetSchema(opts.TargetConnectionString);
        }

        opts.DatetimeTimezone = PromptDatetimeTimezone();

        return opts;
    }

    private static MigrationMode PromptMigrationMode()
    {
        AnsiConsole.MarkupLine("[bold cyan]Migration mode[/]");
        var choice = AnsiConsole.Prompt(new SelectionPrompt<string>()
            .Title("What do you want to migrate?")
            .AddChoices("Schema + Data", "Schema only", "Data only"));

        return choice switch
        {
            "Schema only" => MigrationMode.SchemaOnly,
            "Data only" => MigrationMode.DataOnly,
            _ => MigrationMode.SchemaAndData
        };
    }

    private static string? PromptDatetimeTimezone()
    {
        AnsiConsole.MarkupLine("[bold cyan]Datetime timezone[/]");
        AnsiConsole.MarkupLine("[grey]MSSQL datetime/datetime2/smalldatetime have no timezone. " +
                               "Enter an IANA timezone (e.g. Europe/Istanbul, UTC) to interpret source values " +
                               "and store them as PostgreSQL timestamptz. Leave empty for no timezone " +
                               "(target columns become 'timestamp without time zone').[/]");

        while (true)
        {
            var input = AnsiConsole.Prompt(new TextPrompt<string>("Timezone (empty = no TZ):")
                .AllowEmpty());

            if (string.IsNullOrWhiteSpace(input))
            {
                AnsiConsole.MarkupLine("[yellow]No timezone selected — datetime columns will use 'timestamp' (no TZ).[/]");
                return null;
            }

            try
            {
                TimeZoneInfo.FindSystemTimeZoneById(input.Trim());
                AnsiConsole.MarkupLine($"[green]✓ Using timezone [bold]{Markup.Escape(input.Trim())}[/].[/]");
                return input.Trim();
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[red]✗ Invalid timezone: {Markup.Escape(ex.Message)}[/]");
            }
        }
    }

    private static string PromptMssql()
    {
        while (true)
        {
            AnsiConsole.MarkupLine("[bold cyan]Source (MSSQL)[/]");
            var mode = AnsiConsole.Prompt(new SelectionPrompt<string>()
                .Title("Connection input mode:")
                .AddChoices("Step-by-step", "Raw connection string"));

            string cs;
            if (mode == "Raw connection string")
            {
                cs = AnsiConsole.Prompt(new TextPrompt<string>("MSSQL connection string:").Secret('*'));
            }
            else
            {
                var host = AnsiConsole.Ask<string>("Host:", "localhost");
                var port = AnsiConsole.Ask<int>("Port:", 1433);
                var db = AnsiConsole.Ask<string>("Database:");
                var user = AnsiConsole.Ask<string>("User:");
                var pwd = AnsiConsole.Prompt(new TextPrompt<string>("Password:").Secret());
                var trust = AnsiConsole.Confirm("Trust server certificate?", true);
                cs = new SqlConnectionStringBuilder
                {
                    DataSource = $"{host},{port}",
                    InitialCatalog = db,
                    UserID = user,
                    Password = pwd,
                    TrustServerCertificate = trust,
                    Encrypt = true
                }.ConnectionString;
            }

            try
            {
                AnsiConsole.Status().Start("Testing MSSQL connection...", _ =>
                {
                    using var conn = new SqlConnection(cs);
                    conn.Open();
                });
                AnsiConsole.MarkupLine("[green]✓ MSSQL connection OK[/]");
                return cs;
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[red]✗ Failed: {Markup.Escape(ex.Message)}[/]");
                if (!AnsiConsole.Confirm("Retry?", true)) throw;
            }
        }
    }

    private static string PromptPostgres()
    {
        while (true)
        {
            AnsiConsole.MarkupLine("[bold cyan]Target (PostgreSQL)[/]");
            var mode = AnsiConsole.Prompt(new SelectionPrompt<string>()
                .Title("Connection input mode:")
                .AddChoices("Step-by-step", "Raw connection string"));

            string cs;
            if (mode == "Raw connection string")
            {
                cs = AnsiConsole.Prompt(new TextPrompt<string>("PostgreSQL connection string:").Secret('*'));
            }
            else
            {
                var host = AnsiConsole.Ask<string>("Host:", "localhost");
                var port = AnsiConsole.Ask<int>("Port:", 5432);
                var db = AnsiConsole.Ask<string>("Database:");
                var user = AnsiConsole.Ask<string>("User:", "postgres");
                var pwd = AnsiConsole.Prompt(new TextPrompt<string>("Password:").Secret());
                cs = new NpgsqlConnectionStringBuilder
                {
                    Host = host,
                    Port = port,
                    Database = db,
                    Username = user,
                    Password = pwd
                }.ConnectionString;
            }

            try
            {
                AnsiConsole.Status().Start("Testing PostgreSQL connection...", _ =>
                {
                    using var conn = new NpgsqlConnection(cs);
                    conn.Open();
                });
                AnsiConsole.MarkupLine("[green]✓ PostgreSQL connection OK[/]");
                return cs;
            }
            catch (PostgresException pex) when (pex.SqlState == "3D000")
            {
                // invalid_catalog_name → database does not exist on the server.
                var builder = new NpgsqlConnectionStringBuilder(cs);
                var dbName = builder.Database;
                AnsiConsole.MarkupLine($"[yellow]Database '{Markup.Escape(dbName ?? "")}' does not exist on the server.[/]");
                if (!AnsiConsole.Confirm($"Create database '{dbName}'?", true))
                {
                    if (!AnsiConsole.Confirm("Retry with different settings?", true)) throw;
                    continue;
                }

                try
                {
                    CreatePostgresDatabase(builder);
                    AnsiConsole.MarkupLine($"[green]✓ Created database '{Markup.Escape(dbName ?? "")}'[/]");
                    using var conn = new NpgsqlConnection(cs);
                    conn.Open();
                    AnsiConsole.MarkupLine("[green]✓ PostgreSQL connection OK[/]");
                    return cs;
                }
                catch (Exception createEx)
                {
                    AnsiConsole.MarkupLine($"[red]✗ Could not create database: {Markup.Escape(createEx.Message)}[/]");
                    if (!AnsiConsole.Confirm("Retry?", true)) throw;
                }
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[red]✗ Failed: {Markup.Escape(ex.Message)}[/]");
                if (!AnsiConsole.Confirm("Retry?", true)) throw;
            }
        }
    }

    private static void CreatePostgresDatabase(NpgsqlConnectionStringBuilder builder)
    {
        var dbName = builder.Database
            ?? throw new InvalidOperationException("Database name is missing from connection string.");

        // Connect to the maintenance 'postgres' database to issue CREATE DATABASE.
        var adminBuilder = new NpgsqlConnectionStringBuilder(builder.ConnectionString) { Database = "postgres" };
        using var conn = new NpgsqlConnection(adminBuilder.ConnectionString);
        conn.Open();

        // Identifier must be quoted; double any embedded quotes.
        var quoted = "\"" + dbName.Replace("\"", "\"\"") + "\"";
        using var cmd = new NpgsqlCommand($"CREATE DATABASE {quoted}", conn);
        cmd.ExecuteNonQuery();
    }

    private static bool CheckTargetSchema(string targetCs)
    {
        using var conn = new NpgsqlConnection(targetCs);
        conn.Open();
        using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'public'", conn);
        var count = Convert.ToInt32(cmd.ExecuteScalar());
        if (count == 0) return false;

        AnsiConsole.MarkupLine($"[yellow]Target 'public' schema has {count} existing tables.[/]");
        return AnsiConsole.Confirm("Drop and recreate 'public' schema?", false);
    }
}
