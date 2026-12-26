using Microsoft.Extensions.Hosting;

namespace GameNet.Accounts.Server.Services;

public sealed class VaultIdleLockService(
    VaultSessionManager vaultSessionManager,
    ILogger<VaultIdleLockService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var wasUnlocked = vaultSessionManager.IsUnlocked;
                vaultSessionManager.LockIfIdle();

                if (wasUnlocked && !vaultSessionManager.IsUnlocked)
                {
                    logger.LogInformation("The local account vault was locked after inactivity.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected during graceful service shutdown.
        }
    }
}
