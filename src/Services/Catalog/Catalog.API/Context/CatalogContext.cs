using Catalog.API.Entities;
using MongoDB.Driver;

namespace Catalog.API.Context;

/// <summary>Holds the Products collection. Registered as a singleton: <see cref="IMongoClient"/> is thread-safe and pools connections.</summary>
public class CatalogContext : ICatalogContext
{
    public CatalogContext(IMongoClient client, IConfiguration configuration)
    {
        var database = client.GetDatabase(configuration.GetValue<string>("DatabaseSettings:DatabaseName"));
        Products = database.GetCollection<Product>(configuration.GetValue<string>("DatabaseSettings:CollectionName"));
    }

    public IMongoCollection<Product> Products { get; }
}
