using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Ordering.Application;
using Ordering.Application.Behaviours;
using Ordering.Application.Exceptions;
using Ordering.Application.Features.Orders.Commands.CheckoutOrder;
using Ordering.Application.Features.Orders.Commands.UpdateOrder;

namespace Platform.Tests;

public class OrderingValidationTests
{
    [Fact]
    public void Validation_behaviour_is_part_of_the_pipeline_for_commands_returning_int()
    {
        // Regression: the behaviour used to be constrained to TResponse : IAsyncResult, so MediatR silently never applied it.
        var provider = new ServiceCollection().AddLogging().AddApplicationServices().BuildServiceProvider();

        var behaviours = provider.GetServices<IPipelineBehavior<CheckoutOrderCommand, int>>().Select(b => b.GetType().GetGenericTypeDefinition());
        var updateBehaviours = provider.GetServices<IPipelineBehavior<UpdateOrderCommand, Unit>>().Select(b => b.GetType().GetGenericTypeDefinition());

        Assert.Contains(typeof(ValidationBehaviour<,>), behaviours);
        Assert.Contains(typeof(ValidationBehaviour<,>), updateBehaviours);
    }

    [Fact]
    public async Task Invalid_checkout_is_rejected_with_field_errors_before_reaching_the_handler()
    {
        var behaviour = new ValidationBehaviour<CheckoutOrderCommand, int>([new CheckoutOrderCommandValidator()]);
        var handlerReached = false;

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            behaviour.Handle(new CheckoutOrderCommand { UserName = "", TotalPrice = 0 }, _ =>
            {
                handlerReached = true;
                return Task.FromResult(1);
            }, CancellationToken.None));

        Assert.False(handlerReached);
        Assert.Contains("UserName", ex.Errors.Keys);
        Assert.Contains("EmailAddress", ex.Errors.Keys);
        Assert.Contains("TotalPrice", ex.Errors.Keys);
    }

    [Fact]
    public async Task Valid_checkout_reaches_the_handler()
    {
        var behaviour = new ValidationBehaviour<CheckoutOrderCommand, int>([new CheckoutOrderCommandValidator()]);

        var result = await behaviour.Handle(
            new CheckoutOrderCommand { UserName = "swn", EmailAddress = "a@b.c", TotalPrice = 10 },
            _ => Task.FromResult(7),
            CancellationToken.None);

        Assert.Equal(7, result);
    }
}
