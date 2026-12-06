using System.Text.Json;
using Basket.API.Entities;
using Basket.API.Repositories.Interfaces;
using Microsoft.Extensions.Caching.Distributed;

namespace Basket.API.Repositories;

public class BasketRepository(IDistributedCache cache) : IBasketRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ShoppingCart?> GetBasket(string userName)
    {
        var basket = await cache.GetStringAsync(userName);

        return string.IsNullOrEmpty(basket)
            ? null
            : JsonSerializer.Deserialize<ShoppingCart>(basket, JsonOptions);
    }

    public async Task<ShoppingCart> UpdateBasket(ShoppingCart basket)
    {
        await cache.SetStringAsync(basket.UserName, JsonSerializer.Serialize(basket, JsonOptions));

        return (await GetBasket(basket.UserName))!;
    }

    public async Task DeleteBasket(string userName) => await cache.RemoveAsync(userName);
}
