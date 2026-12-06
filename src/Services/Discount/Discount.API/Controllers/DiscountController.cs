using System.Net;
using Discount.Core.Entities;
using Discount.Core.Repositories;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Discount.API.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
public class DiscountController(IDiscountRepository repository, ILogger<DiscountController> logger) : ControllerBase
{
    [HttpGet("{productName}", Name = "GetDiscount")]
    [ProducesResponseType(typeof(Coupon), (int)HttpStatusCode.OK)]
    public async Task<ActionResult<Coupon>> GetDiscount(string productName)
    {
        var discount = await repository.GetDiscount(productName);
        logger.LogInformation("Discount for {ProductName} is {Amount}", productName, discount.Amount);
        return Ok(discount);
    }

    [HttpPost]
    [ProducesResponseType(typeof(Coupon), (int)HttpStatusCode.Created)]
    [ProducesResponseType(typeof(ProblemDetails), (int)HttpStatusCode.Conflict)]
    public async Task<ActionResult<Coupon>> CreateDiscount([FromBody] Coupon coupon)
    {
        try
        {
            await repository.CreateDiscount(coupon);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            logger.LogWarning("A discount for {ProductName} already exists", coupon.ProductName);
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Discount already exists",
                Detail = $"A discount for '{coupon.ProductName}' already exists."
            });
        }

        logger.LogInformation("Discount for {ProductName} created with amount {Amount}", coupon.ProductName, coupon.Amount);
        return CreatedAtRoute("GetDiscount", new { productName = coupon.ProductName }, coupon);
    }

    [HttpPut]
    [ProducesResponseType(typeof(Coupon), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.NotFound)]
    public async Task<ActionResult<Coupon>> UpdateDiscount([FromBody] Coupon coupon)
    {
        if (!await repository.UpdateDiscount(coupon))
        {
            logger.LogWarning("Discount {CouponId} was not found for update", coupon.Id);
            return NotFound();
        }

        logger.LogInformation("Discount {CouponId} updated", coupon.Id);
        return Ok(coupon);
    }

    [HttpDelete("{productName}", Name = "DeleteDiscount")]
    [ProducesResponseType(typeof(bool), (int)HttpStatusCode.OK)]
    public async Task<ActionResult<bool>> DeleteDiscount(string productName)
    {
        var deleted = await repository.DeleteDiscount(productName);
        logger.LogInformation("Discount for {ProductName} deleted: {Deleted}", productName, deleted);
        return Ok(deleted);
    }
}
