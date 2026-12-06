using AutoMapper;
using Discount.Core.Entities;
using Discount.Core.Repositories;
using Discount.Grpc.Protos;
using Grpc.Core;

namespace Discount.Grpc.Services;

public class DiscountService(IDiscountRepository repository, IMapper mapper, ILogger<DiscountService> logger)
    : DiscountProtoService.DiscountProtoServiceBase
{
    public override async Task<CouponModel> GetDiscount(GetDiscountRequest request, ServerCallContext context)
    {
        var coupon = await repository.GetDiscount(request.ProductName);

        logger.LogInformation("Discount retrieved for {ProductName}: {Amount}", request.ProductName, coupon.Amount);
        return mapper.Map<CouponModel>(coupon);
    }

    public override async Task<CouponModel> CreateDiscount(CreateDiscountRequest request, ServerCallContext context)
    {
        var coupon = mapper.Map<Coupon>(request.Coupon);

        try
        {
            await repository.CreateDiscount(coupon);
        }
        catch (Npgsql.PostgresException ex) when (ex.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation)
        {
            throw new RpcException(new Status(StatusCode.AlreadyExists, $"A discount for '{coupon.ProductName}' already exists."));
        }

        logger.LogInformation("Discount created for {ProductName}", coupon.ProductName);
        return mapper.Map<CouponModel>(coupon);
    }

    public override async Task<CouponModel> UpdateDiscount(UpdateDiscountRequest request, ServerCallContext context)
    {
        var coupon = mapper.Map<Coupon>(request.Coupon);

        if (!await repository.UpdateDiscount(coupon))
        {
            throw new RpcException(new Status(StatusCode.NotFound, $"Discount with id {coupon.Id} was not found."));
        }

        logger.LogInformation("Discount updated for {ProductName}", coupon.ProductName);
        return mapper.Map<CouponModel>(coupon);
    }

    public override async Task<DeleteDiscountResponse> DeleteDiscount(DeleteDiscountRequest request, ServerCallContext context)
    {
        var deleted = await repository.DeleteDiscount(request.ProductName);
        logger.LogInformation("Discount for {ProductName} deleted: {Deleted}", request.ProductName, deleted);

        return new DeleteDiscountResponse { Success = deleted };
    }
}
