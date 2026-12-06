using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Polly;
using Polly.Retry;

namespace Ordering.API.Extensions;

public static class HostExtensions
{
    /// <summary>Applies EF Core migrations and runs the seeder, retrying while SQL Server is starting up.</summary>
    public static async Task<IHost> MigrateDatabaseAsync<TContext>(this IHost host, Func<TContext, IServiceProvider, Task> seeder)
        where TContext : DbContext
    {
        using var scope = host.Services.CreateScope();
        var services = scope.ServiceProvider;
        var logger = services.GetRequiredService<ILogger<TContext>>();
        var context = services.GetRequiredService<TContext>();

        var pipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<SqlException>(),
                MaxRetryAttempts = 6,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromSeconds(2),
                OnRetry = args =>
                {
                    logger.LogWarning(args.Outcome.Exception, "SQL Server not ready, retry {AttemptNumber} in {Delay}", args.AttemptNumber + 1, args.RetryDelay);
                    return ValueTask.CompletedTask;
                }
            })
            .Build();

        logger.LogInformation("Migrating database associated with context {DbContextName}", typeof(TContext).Name);

        await pipeline.ExecuteAsync(async token =>
        {
            await context.Database.MigrateAsync(token);
            await seeder(context, services);
        });

        logger.LogInformation("Migrated database associated with context {DbContextName}", typeof(TContext).Name);
        return host;
    }
}
