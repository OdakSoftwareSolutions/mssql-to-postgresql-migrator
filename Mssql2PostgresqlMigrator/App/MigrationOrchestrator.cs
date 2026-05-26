using Microsoft.Extensions.Logging;
using Mssql2PostgresqlMigrator.Config;
using Mssql2PostgresqlMigrator.Data;
using Mssql2PostgresqlMigrator.Dependency;
using Mssql2PostgresqlMigrator.Inspection;
using Mssql2PostgresqlMigrator.Inspection.Models;
using Mssql2PostgresqlMigrator.Schema;
using Spectre.Console;

namespace Mssql2PostgresqlMigrator.App;

public sealed class MigrationOrchestrator
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<MigrationOrchestrator> _log;

    public MigrationOrchestrator(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
        _log = loggerFactory.CreateLogger<MigrationOrchestrator>();
    }

    public void Run(MigrationOptions options)
    {
        AnsiConsole.Write(new Rule("[yellow]Inspecting source schema[/]").LeftJustified());
        var inspector = new MssqlSchemaInspector(options.SourceConnectionString);
        var tables = inspector.Inspect();
        AnsiConsole.MarkupLine($"Found [green]{tables.Count}[/] tables.");

        tables = SelectTables(tables);
        AnsiConsole.MarkupLine($"Selected [green]{tables.Count}[/] tables for migration.");

        AnsiConsole.Write(new Rule("[yellow]Resolving FK dependencies[/]").LeftJustified());
        AnsiConsole.MarkupLine("  [grey]→ Running Tarjan SCC + topological sort...[/]");
        var resolver = new DependencyResolver();
        var order = resolver.Resolve(tables);
        AnsiConsole.MarkupLine($"  [green]✓[/] Ordered {order.OrderedTables.Count} tables");
        if (order.Cycles.Count > 0)
        {
            AnsiConsole.MarkupLine($"[orange3]Detected {order.Cycles.Count} cycle(s):[/]");
            foreach (var c in order.Cycles)
                AnsiConsole.MarkupLine($"  - {Markup.Escape(string.Join(" ↔ ", c))}");
            AnsiConsole.MarkupLine("[grey](FKs will be created after data load, so cycles are handled.)[/]");
        }

        var schemaGen = new SchemaGenerator(options.TargetConnectionString, options.DatetimeTimezone,
            _loggerFactory.CreateLogger<SchemaGenerator>());

        var doSchema = options.Mode != MigrationMode.DataOnly;
        var doData = options.Mode != MigrationMode.SchemaOnly;

        if (doSchema)
        {
            if (options.DropTargetPublicSchema)
            {
                AnsiConsole.Write(new Rule("[yellow]Dropping target public schema[/]").LeftJustified());
                schemaGen.DropPublicSchema();
            }

            AnsiConsole.MarkupLine("  [grey]→ Ensuring required extensions (pgcrypto)...[/]");
            schemaGen.EnsureExtensions();
            AnsiConsole.MarkupLine("  [green]✓[/] Extensions ready");

            AnsiConsole.Write(new Rule("[yellow]Creating tables (no FKs)[/]").LeftJustified());
            schemaGen.CreateTables(order.OrderedTables);
        }

        if (doData)
        {
            AnsiConsole.Write(new Rule("[yellow]Copying data[/]").LeftJustified());
            var dataMigrator = new DataMigrator(options.SourceConnectionString, options.TargetConnectionString,
                options.DatetimeTimezone, _loggerFactory.CreateLogger<DataMigrator>());
            dataMigrator.Migrate(order.OrderedTables);
        }

        if (doSchema)
        {
            AnsiConsole.Write(new Rule("[yellow]Creating foreign keys[/]").LeftJustified());
            var fkManager = new ForeignKeyManager(options.TargetConnectionString,
                _loggerFactory.CreateLogger<ForeignKeyManager>());
            fkManager.CreateAll(order.OrderedTables);
        }

        if (doData)
        {
            AnsiConsole.Write(new Rule("[yellow]Resetting identity sequences[/]").LeftJustified());
            var seqResetter = new SequenceResetter(options.TargetConnectionString,
                _loggerFactory.CreateLogger<SequenceResetter>());
            seqResetter.ResetAll(order.OrderedTables);
        }

        AnsiConsole.Write(new Rule("[green]Migration complete[/]").LeftJustified());
    }

    private static List<TableDef> SelectTables(List<TableDef> tables)
    {
        if (tables.Count == 0) return tables;

        var includeAll = AnsiConsole.Confirm("Migrate all tables?", true);
        if (includeAll) return tables;

        var ordered = tables.OrderBy(t => t.QualifiedName).ToList();
        var choices = ordered.Select(t => t.QualifiedName).ToList();

        var picked = AnsiConsole.Prompt(new MultiSelectionPrompt<string>()
            .Title("Select tables to migrate ([grey](space toggles, enter confirms)[/]):")
            .PageSize(20)
            .MoreChoicesText("[grey](Move up and down to reveal more)[/]")
            .InstructionsText("[grey](Press [blue]<space>[/] to toggle, [green]<enter>[/] to confirm)[/]")
            .AddChoices(choices));

        var pickedSet = new HashSet<string>(picked, StringComparer.Ordinal);
        var filtered = ordered.Where(t => pickedSet.Contains(t.QualifiedName)).ToList();

        if (filtered.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]No tables selected — aborting.[/]");
            throw new InvalidOperationException("No tables were selected for migration.");
        }

        var keptKeys = new HashSet<string>(filtered.Select(t => t.QualifiedName), StringComparer.Ordinal);
        var droppedFkCount = 0;
        foreach (var t in filtered)
        {
            var before = t.ForeignKeys.Count;
            t.ForeignKeys.RemoveAll(fk =>
                !keptKeys.Contains($"{fk.ReferencedSchema}.{fk.ReferencedTable}"));
            droppedFkCount += before - t.ForeignKeys.Count;
        }

        if (droppedFkCount > 0)
            AnsiConsole.MarkupLine($"[yellow]Dropped {droppedFkCount} FK(s) that reference excluded tables.[/]");

        return filtered;
    }
}
