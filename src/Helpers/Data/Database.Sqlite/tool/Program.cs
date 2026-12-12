// aidev-db: create, migrate, check and back up an AiDevHelpers database file without starting the server.
// Stop the AiDevHelpers service before running it on a file the service holds open.
using AiDevHelpers.Data.Database;
using AiDevHelpers.Data.Database.Sqlite;
using AiDevHelpers.Data.Database.Sqlite.Maintenance;
using Microsoft.Extensions.DependencyInjection;

const string Usage = "usage: aidev-db init <file> | check <file> | backup <file> <destination>";

if (args.Length < 2)
{
    Console.Error.WriteLine(Usage);
    return 2;
}

string command = args[0];
string file = Path.GetFullPath(args[1]);

try
{
    switch (command)
    {
        case "init":
            {
                ServiceCollection services = new();
                _ = services.AddLogging();
                _ = services.AddAiDevSqlite(file);
                await services.BuildServiceProvider().GetRequiredService<DatabaseInitializer>().InitializeAsync();
                Console.WriteLine($"Initialized {file}");
                return 0;
            }

        case "check":
            {
                string result = await DatabaseMaintenance.IntegrityCheckAsync(file);
                Console.WriteLine(result);
                return result == "ok" ? 0 : 1;
            }

        case "backup" when args.Length >= 3:
            {
                string destination = Path.GetFullPath(args[2]);
                await DatabaseMaintenance.BackupAsync(file, destination);
                Console.WriteLine($"Backed up to {destination}");
                return 0;
            }

        default:
            Console.Error.WriteLine(Usage);
            return 2;
    }
}
catch (Exception ex)
{
    // Type and message only: no stack traces in tool output.
    Console.Error.WriteLine($"{ex.GetType().Name}: {ex.Message}");
    return 1;
}

