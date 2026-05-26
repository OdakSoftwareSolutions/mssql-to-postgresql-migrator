using Mssql2PostgresqlMigrator.App;
using Mssql2PostgresqlMigrator.Prompting;
using Serilog;
using Serilog.Extensions.Logging;
using Spectre.Console;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console(outputTemplate:
        "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File("migration-.log", rollingInterval: RollingInterval.Day)
    .CreateLogger();

using var loggerFactory = new SerilogLoggerFactory(Log.Logger);

try
{
    var prompter = new ConnectionPrompter();
    var options = prompter.Prompt();

    var orchestrator = new MigrationOrchestrator(loggerFactory);
    orchestrator.Run(options);
}
catch (Exception ex)
{
    AnsiConsole.WriteException(ex);
    Log.Error(ex, "Migration failed");
    Environment.ExitCode = 1;
}
finally
{
    Log.CloseAndFlush();
}
