using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed class StudentRetentionWorker(IServiceScopeFactory scopes, ILogger<StudentRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Startup delay allows the host and externally applied migrations to become available.
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<StudentVerificationService>();
                while (await service.PurgeExpiredAsync(stoppingToken) == 100) { }
                var db = scope.ServiceProvider.GetRequiredService<EcommerceApp.Data.AppDbContext>();
                var cutoff = DateTime.UtcNow.AddDays(-7);
                await db.CartMutations.Where(x => x.CreatedAtUtc < cutoff).ExecuteDeleteAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogError(error, "Student evidence retention failed; retrying next hour."); }
        }
    }
}
