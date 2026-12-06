using AutoMapper;
using EventBus.Messages.Events;
using MassTransit;
using MediatR;
using Ordering.Application.Features.Orders.Commands.CheckoutOrder;

namespace Ordering.API.EventBusConsumer;

public class BasketCheckoutConsumer(IMediator mediator, IMapper mapper, ILogger<BasketCheckoutConsumer> logger)
    : IConsumer<BasketCheckoutEvent>
{
    public async Task Consume(ConsumeContext<BasketCheckoutEvent> context)
    {
        var command = mapper.Map<CheckoutOrderCommand>(context.Message);
        var orderId = await mediator.Send(command, context.CancellationToken);

        logger.LogInformation("BasketCheckoutEvent {EventId} consumed; created order {OrderId} for {UserName}",
            context.Message.Id, orderId, context.Message.UserName);
    }
}
