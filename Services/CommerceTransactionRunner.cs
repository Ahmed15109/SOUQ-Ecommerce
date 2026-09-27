using System.Data;
using EcommerceApp.Data;
using Microsoft.EntityFrameworkCore;

namespace EcommerceApp.Services;

public sealed class CommerceRuleException(string message) : Exception(message);

/// <summary>Each retry owns fresh tracked state; callers keep all database effects in this unit of work.</summary>
public sealed class CommerceTransactionRunner(IDbContextFactory<AppDbContext> factory)
{
    public async Task<T> ExecuteAsync<T>(Func<AppDbContext, Task<T>> operation, CancellationToken cancellationToken = default)
    {
        await using var strategyContext = await factory.CreateDbContextAsync(cancellationToken);
        var strategy = strategyContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var context = await factory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var result = await operation(context);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }
}
