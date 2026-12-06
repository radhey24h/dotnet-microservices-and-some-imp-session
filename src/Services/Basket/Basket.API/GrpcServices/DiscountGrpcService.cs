using Discount.Grpc.Protos;

namespace Basket.API.GrpcServices;

public class DiscountGrpcService(DiscountProtoService.DiscountProtoServiceClient discountProtoService)
{
    public async Task<CouponModel> GetDiscount(string productName, CancellationToken cancellationToken = default)
    {
        var request = new GetDiscountRequest { ProductName = productName };
        return await discountProtoService.GetDiscountAsync(request, cancellationToken: cancellationToken);
    }
}
