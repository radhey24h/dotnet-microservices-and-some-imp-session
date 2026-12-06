using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Polly;
using Polly.Retry;

namespace Discount.Core;

/// <summary>
/// Creates the Coupon table and seeds sample coupons. Safe to run from several replicas / both Discount
/// services at the same time (Postgres advisory lock) and never drops existing data.
/// </summary>
public static class DiscountDatabaseMigrator
{
    private const long AdvisoryLockKey = 727_274;

    public static IHost MigrateDiscountDatabase(this IHost host)
    {
        using var scope = host.Services.CreateScope();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Discount.Migration");
        var connectionString = configuration.GetValue<string>("DatabaseSettings:ConnectionString")
            ?? throw new InvalidOperationException("DatabaseSettings:ConnectionString is not configured.");

        var pipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<NpgsqlException>().Handle<TimeoutException>(),
                MaxRetryAttempts = 6,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromSeconds(2),
                OnRetry = args =>
                {
                    logger.LogWarning(args.Outcome.Exception, "Postgres not ready, retry {AttemptNumber} in {Delay}", args.AttemptNumber + 1, args.RetryDelay);
                    return ValueTask.CompletedTask;
                }
            })
            .Build();

        logger.LogInformation("Migrating Discount database");
        pipeline.Execute(() => Migrate(connectionString));
        logger.LogInformation("Discount database is up to date");

        return host;
    }

    private static void Migrate(string connectionString)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();

        Execute(connection, transaction, $"SELECT pg_advisory_xact_lock({AdvisoryLockKey})");

        Execute(connection, transaction, """
            CREATE TABLE IF NOT EXISTS Coupon(
                Id SERIAL PRIMARY KEY,
                ProductName VARCHAR(100) NOT NULL,
                Description TEXT,
                Amount INT NOT NULL DEFAULT 0)
            """);
        Execute(connection, transaction, "ALTER TABLE Coupon ALTER COLUMN ProductName TYPE VARCHAR(100)");
        Execute(connection, transaction, "CREATE UNIQUE INDEX IF NOT EXISTS ux_coupon_productname ON Coupon(ProductName)");

        Seed(connection, transaction, "IPhone X", "IPhone Discount", 150);
        Seed(connection, transaction, "Samsung 10", "Samsung Discount", 100);

        transaction.Commit();
    }

    private static void Seed(NpgsqlConnection connection, NpgsqlTransaction transaction, string productName, string description, int amount)
    {
        using var command = new NpgsqlCommand(
            "INSERT INTO Coupon(ProductName, Description, Amount) VALUES(@name, @description, @amount) ON CONFLICT (ProductName) DO NOTHING",
            connection, transaction);
        command.Parameters.AddWithValue("name", productName);
        command.Parameters.AddWithValue("description", description);
        command.Parameters.AddWithValue("amount", amount);
        command.ExecuteNonQuery();
    }

    private static void Execute(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        using var command = new NpgsqlCommand(sql, connection, transaction);
        command.ExecuteNonQuery();
    }
}
