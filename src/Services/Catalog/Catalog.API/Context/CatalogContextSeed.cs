using Catalog.API.Entities;
using MongoDB.Driver;

namespace Catalog.API.Context;

/// <summary>Seeds sample products once, in the background, retrying until MongoDB is reachable.</summary>
public sealed class CatalogContextSeed(ICatalogContext context, ILogger<CatalogContextSeed> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var attempt = 1; attempt <= 10 && !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                if (!await context.Products.Find(_ => true).AnyAsync(stoppingToken))
                {
                    await context.Products.InsertManyAsync(GetPreConfiguredProducts(), cancellationToken: stoppingToken);
                    logger.LogInformation("Seeded the product catalog with sample data");
                }

                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "MongoDB is not ready for seeding (attempt {Attempt}/10)", attempt);
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }

    private static IEnumerable<Product> GetPreConfiguredProducts()
    {
        const string description =
            "Lorem ipsum dolor sit amet, consectetur adipisicing elit. Ut, tenetur natus doloremque laborum quos iste ipsum rerum obcaecati impedit odit illo dolorum ab tempora nihil dicta earum fugiat. Temporibus, voluptatibus.";
        const string summary =
            "This phone is the company's biggest change to its flagship smartphone in years. It includes a borderless.";

        return
        [
            new Product { Id = "602d2149e773f2a3990b47f5", Name = "IPhone X", Summary = summary, Description = description, ImageFile = "product-1.png", Price = 950.00M, Category = "Smart Phone" },
            new Product { Id = "602d2149e773f2a3990b47f6", Name = "Samsung 10", Summary = summary, Description = description, ImageFile = "product-2.png", Price = 840.00M, Category = "Smart Phone" },
            new Product { Id = "602d2149e773f2a3990b47f7", Name = "Huawei Plus", Summary = summary, Description = description, ImageFile = "product-3.png", Price = 650.00M, Category = "White Appliances" },
            new Product { Id = "602d2149e773f2a3990b47f8", Name = "Xiaomi Mi 9", Summary = summary, Description = description, ImageFile = "product-4.png", Price = 470.00M, Category = "White Appliances" },
            new Product { Id = "602d2149e773f2a3990b47f9", Name = "HTC U11+ Plus", Summary = summary, Description = description, ImageFile = "product-5.png", Price = 380.00M, Category = "Smart Phone" },
            new Product { Id = "602d2149e773f2a3990b47fa", Name = "LG G7 ThinQ", Summary = summary, Description = description, ImageFile = "product-6.png", Price = 240.00M, Category = "Home Kitchen" }
        ];
    }
}
