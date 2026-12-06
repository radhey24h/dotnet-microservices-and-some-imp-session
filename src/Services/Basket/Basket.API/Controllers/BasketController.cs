using System.Net;
using AutoMapper;
using Basket.API.Entities;
using Basket.API.GrpcServices;
using Basket.API.Repositories.Interfaces;
using EventBus.Messages.Events;
using MassTransit;
using Microsoft.AspNetCore.Mvc;

namespace Basket.API.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
public class BasketController(
    IBasketRepository repository,
    DiscountGrpcService discountGrpcService,
    IPublishEndpoint publishEndpoint,
    IMapper mapper,
    ILogger<BasketController> logger) : ControllerBase
{
    [HttpGet("{userName}", Name = "GetBasket")]
    [ProducesResponseType(typeof(ShoppingCart), (int)HttpStatusCode.OK)]
    public async Task<ActionResult<ShoppingCart>> GetBasket(string userName)
    {
        var basket = await repository.GetBasket(userName);
        return Ok(basket ?? new ShoppingCart(userName));
    }

    /// <summary>
    /// Stores the basket. Item prices must be the catalog (list) price: the current discount of each product is
    /// fetched from Discount.Grpc and subtracted here.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(ShoppingCart), (int)HttpStatusCode.OK)]
    public async Task<ActionResult<ShoppingCart>> UpdateBasket([FromBody] ShoppingCart basket, CancellationToken cancellationToken)
    {
        var discounts = await Task.WhenAll(basket.Items.Select(item =>
            discountGrpcService.GetDiscount(item.ProductName, cancellationToken)));

        for (var i = 0; i < basket.Items.Count; i++)
        {
            var item = basket.Items[i];
            item.Price = Math.Max(0, item.Price - discounts[i].Amount);
        }

        var updated = await repository.UpdateBasket(basket);
        logger.LogInformation("Basket of {UserName} updated: {ItemCount} items, total {TotalPrice}",
            basket.UserName, basket.Items.Count, updated.TotalPrice);

        return Ok(updated);
    }

    [HttpDelete("{userName}", Name = "DeleteBasket")]
    [ProducesResponseType((int)HttpStatusCode.OK)]
    public async Task<IActionResult> DeleteBasket(string userName)
    {
        await repository.DeleteBasket(userName);
        logger.LogInformation("Basket of {UserName} deleted", userName);
        return Ok();
    }

    [HttpPost("[action]")]
    [ProducesResponseType((int)HttpStatusCode.Accepted)]
    [ProducesResponseType((int)HttpStatusCode.BadRequest)]
    public async Task<IActionResult> Checkout([FromBody] BasketCheckout basketCheckout)
    {
        var basket = await repository.GetBasket(basketCheckout.UserName);
        if (basket is null || basket.Items.Count == 0)
        {
            logger.LogWarning("Checkout rejected: basket of {UserName} is empty or missing", basketCheckout.UserName);
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Basket is empty",
                Detail = $"There is nothing to check out for '{basketCheckout.UserName}'."
            });
        }

        // The total is always taken from the stored basket, never from the client.
        var eventMessage = mapper.Map<BasketCheckoutEvent>(basketCheckout);
        eventMessage.TotalPrice = basket.TotalPrice;
        await publishEndpoint.Publish(eventMessage);

        await repository.DeleteBasket(basket.UserName);

        logger.LogInformation("Checkout accepted for {UserName}: BasketCheckoutEvent {EventId} published, total {TotalPrice}",
            basket.UserName, eventMessage.Id, eventMessage.TotalPrice);

        return Accepted();
    }
}
