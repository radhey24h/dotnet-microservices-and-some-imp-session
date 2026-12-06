using AutoMapper;
using MediatR;
using Microsoft.Extensions.Logging;
using Ordering.Application.Contracts.Infrastructure;
using Ordering.Application.Contracts.Persistence;
using Ordering.Application.Models;
using Ordering.Domain.Entities;

namespace Ordering.Application.Features.Orders.Commands.CheckoutOrder;

public class CheckoutOrderCommandHandler(
    IOrderRepository orderRepository,
    IMapper mapper,
    IEmailService emailService,
    ILogger<CheckoutOrderCommandHandler> logger) : IRequestHandler<CheckoutOrderCommand, int>
{
    public async Task<int> Handle(CheckoutOrderCommand request, CancellationToken cancellationToken)
    {
        var orderEntity = mapper.Map<Order>(request);
        var newOrder = await orderRepository.AddAsync(orderEntity);

        logger.LogInformation("Order {OrderId} created for {UserName}, total {TotalPrice}", newOrder.Id, newOrder.UserName, newOrder.TotalPrice);

        await SendMail(newOrder);

        return newOrder.Id;
    }

    private async Task SendMail(Order order)
    {
        var email = new Email
        {
            To = order.EmailAddress,
            Subject = $"Order {order.Id} was created",
            Body = $"Hi {order.FirstName}, your order {order.Id} (total {order.TotalPrice:0.00}) was created."
        };

        try
        {
            await emailService.SendEmail(email);
        }
        catch (Exception ex)
        {
            // The order is already persisted; a mail failure must not fail the checkout.
            logger.LogError(ex, "Confirmation e-mail for order {OrderId} could not be sent", order.Id);
        }
    }
}
