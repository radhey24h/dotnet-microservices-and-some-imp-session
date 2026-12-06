using Catalog.API.Context;
using Catalog.API.Entities;
using MongoDB.Driver;

namespace Catalog.API.Repositories;

public class ProductRepository(ICatalogContext context) : IProductRepository
{
    public async Task<IEnumerable<Product>> GetProducts() =>
        await context.Products.Find(_ => true).ToListAsync();

    public async Task<Product?> GetProduct(string id) =>
        await context.Products.Find(p => p.Id == id).FirstOrDefaultAsync();

    public async Task<IEnumerable<Product>> GetProductByName(string name)
    {
        var filter = Builders<Product>.Filter.Regex(p => p.Name,
            new MongoDB.Bson.BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(name), "i"));
        return await context.Products.Find(filter).ToListAsync();
    }

    public async Task<IEnumerable<Product>> GetProductByCategory(string categoryName)
    {
        var filter = Builders<Product>.Filter.Eq(p => p.Category, categoryName);
        return await context.Products.Find(filter).ToListAsync();
    }

    public async Task CreateProduct(Product product) =>
        await context.Products.InsertOneAsync(product);

    public async Task<bool> UpdateProduct(Product product)
    {
        var result = await context.Products.ReplaceOneAsync(p => p.Id == product.Id, product);
        return result.IsAcknowledged && result.MatchedCount > 0;
    }

    public async Task<bool> DeleteProduct(string id)
    {
        var result = await context.Products.DeleteOneAsync(Builders<Product>.Filter.Eq(p => p.Id, id));
        return result.IsAcknowledged && result.DeletedCount > 0;
    }
}
