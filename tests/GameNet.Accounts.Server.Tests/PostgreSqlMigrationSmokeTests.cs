using GameNet.Accounts.Server.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace GameNet.Accounts.Server.Tests;

public sealed class PostgreSqlMigrationSmokeTests
{
    [Fact]
    public async Task InitialMigration_CreatesRequiredTablesAndSafetyIndexes()
    {
        var connectionString = Environment.GetEnvironmentVariable("GAMENET_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // The dedicated PostgreSQL workflow supplies this variable.
            return;
        }

        var options = new DbContextOptionsBuilder<GameNetDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new GameNetDbContext(options);
        await db.Database.MigrateAsync();
        await db.Database.OpenConnectionAsync();

        try
        {
            await using var tableCommand = db.Database.GetDbConnection().CreateCommand();
            tableCommand.CommandText = """
                SELECT COUNT(*)
                FROM information_schema.tables
                WHERE table_schema = 'public'
                  AND table_name = ANY (ARRAY[
                    'vault_state',
                    'managed_accounts',
                    'managed_devices',
                    'account_assignments',
                    'launcher_profiles',
                    'audit_events',
                    'device_request_nonces'
                  ])
                """;

            var tableCount = Convert.ToInt32(await tableCommand.ExecuteScalarAsync());
            Assert.Equal(7, tableCount);

            await using var indexCommand = db.Database.GetDbConnection().CreateCommand();
            indexCommand.CommandText = """
                SELECT COUNT(*)
                FROM pg_indexes
                WHERE schemaname = 'public'
                  AND indexname = ANY (ARRAY[
                    'IX_account_assignments_Device_Service_Active',
                    'IX_account_assignments_Account_Active',
                    'IX_device_request_nonces_DeviceId_NonceHash'
                  ])
                """;

            var indexCount = Convert.ToInt32(await indexCommand.ExecuteScalarAsync());
            Assert.Equal(3, indexCount);

            await using var historyCommand = db.Database.GetDbConnection().CreateCommand();
            historyCommand.CommandText = """
                SELECT COUNT(*)
                FROM "__EFMigrationsHistory"
                WHERE "MigrationId" = '202612170001_InitialSchema'
                """;

            var migrationCount = Convert.ToInt32(await historyCommand.ExecuteScalarAsync());
            Assert.Equal(1, migrationCount);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
