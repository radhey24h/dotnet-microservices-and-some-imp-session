using System.Net;
using Microsoft.AspNetCore.Mvc;
using Shopping.Aggregator.Models;
using Shopping.Aggregator.Services;

namespace Shopping.Aggregator.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
public class ShoppingController(
    ICatalogService catalogService,
    IBasketService basketService,
    IOrderService orderService,
    ILogger<ShoppingController> logger) : ControllerBase
{
    /// <summary>Basket (enriched with catalog details) plus order history of one user, in a single call.</summary>
    [HttpGet("{userName}", Name = "GetShopping")]
    [ProducesResponseType(typeof(ShoppingModel), (int)HttpStatusCode.OK)]
    public async Task<ActionResult<ShoppingModel>> GetShopping(string userName, CancellationToken cancellationToken)
    {
        var basketTask = basketService.GetBasket(userName, cancellationToken);
        var ordersTask = orderService.GetOrdersByUserName(userName, cancellationToken);
        await Task.WhenAll(basketTask, ordersTask);

        var basket = await basketTask;

        var products = await Task.WhenAll(basket.Items
            .Select(i => i.ProductId)
            .Distinct()
            .Select(id => GetProductOrNull(id, cancellationToken)));
        var productsById = products.Where(p => p is not null).ToDictionary(p => p!.Id, p => p!);

        foreach (var item in basket.Items)
        {
            if (!productsById.TryGetValue(item.ProductId, out var product))
            {
                continue;
            }

            item.ProductName = product.Name;
            item.Category = product.Category;
            item.Summary = product.Summary;
            item.Description = product.Description;
            item.ImageFile = product.ImageFile;
        }

        return Ok(new ShoppingModel
        {
            UserName = userName,
            BasketWithProducts = basket,
            Orders = await ordersTask
        });
    }

    private async Task<CatalogModel?> GetProductOrNull(string productId, CancellationToken cancellationToken)
    {
        try
        {
            return await catalogService.GetCatalog(productId, cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // A product that was removed from the catalog must not break the whole shopping view.
            logger.LogWarning("Product {ProductId} of a basket item no longer exists in the catalog", productId);
            return null;
        }
    }
}
