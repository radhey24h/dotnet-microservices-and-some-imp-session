using Shopping.Aggregator.Extensions;
using Shopping.Aggregator.Models;

namespace Shopping.Aggregator.Services;

public interface ICatalogService
{
    Task<CatalogModel> GetCatalog(string id, CancellationToken cancellationToken = default);
}

public interface IBasketService
{
    Task<BasketModel> GetBasket(string userName, CancellationToken cancellationToken = default);
}

public interface IOrderService
{
    Task<IEnumerable<OrderResponseModel>> GetOrdersByUserName(string userName, CancellationToken cancellationToken = default);
}

public class CatalogService(HttpClient client) : ICatalogService
{
    public async Task<CatalogModel> GetCatalog(string id, CancellationToken cancellationToken = default)
    {
        var response = await client.GetAsync($"/api/v1/Catalog/{Uri.EscapeDataString(id)}", cancellationToken);
        return await response.ReadContentAs<CatalogModel>(cancellationToken);
    }
}

public class BasketService(HttpClient client) : IBasketService
{
    public async Task<BasketModel> GetBasket(string userName, CancellationToken cancellationToken = default)
    {
        var response = await client.GetAsync($"/api/v1/Basket/{Uri.EscapeDataString(userName)}", cancellationToken);
        return await response.ReadContentAs<BasketModel>(cancellationToken);
    }
}

public class OrderService(HttpClient client) : IOrderService
{
    public async Task<IEnumerable<OrderResponseModel>> GetOrdersByUserName(string userName, CancellationToken cancellationToken = default)
    {
        var response = await client.GetAsync($"/api/v1/Order/{Uri.EscapeDataString(userName)}", cancellationToken);
        return await response.ReadContentAs<List<OrderResponseModel>>(cancellationToken);
    }
}
