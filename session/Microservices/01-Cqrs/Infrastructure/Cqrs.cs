using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Session.Cqrs.Infrastructure;

// ----------------------------------------------------------------------------------------------
// The whole "framework" of CQRS is this file. It is a hand-rolled mediator (like MediatR) so that
// you can step into it with the debugger and see that there is no magic.
//
//   Command  = intent to change state     -> goes to the WRITE model, returns (almost) nothing
//   Query    = question about state       -> goes to the READ model, never changes anything
// ----------------------------------------------------------------------------------------------

public interface ICommand<TResult>;

public interface IQuery<TResult>;

public interface ICommandHandler<in TCommand, TResult> where TCommand : ICommand<TResult>
{
    Task<TResult> Handle(TCommand command, CancellationToken cancellationToken);
}

public interface IQueryHandler<in TQuery, TResult> where TQuery : IQuery<TResult>
{
    Task<TResult> Handle(TQuery query, CancellationToken cancellationToken);
}

public sealed class Dispatcher(IServiceProvider services, ILogger<Dispatcher> logger)
{
    public Task<TResult> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default) =>
        Invoke<TResult>(typeof(ICommandHandler<,>), command, "COMMAND", cancellationToken);

    public Task<TResult> Ask<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default) =>
        Invoke<TResult>(typeof(IQueryHandler<,>), query, "QUERY  ", cancellationToken);

    private async Task<TResult> Invoke<TResult>(Type openHandlerType, object request, string kind, CancellationToken cancellationToken)
    {
        // ICommandHandler<PlaceOrderCommand, Guid>  -> resolved from DI, one handler per request type
        var handlerType = openHandlerType.MakeGenericType(request.GetType(), typeof(TResult));
        var handler = services.GetRequiredService(handlerType);

        logger.LogInformation("{Kind} {Request} -> {Handler}", kind, request.GetType().Name, handler.GetType().Name);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            // <-- F11 here to step into the handler
            var task = (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [request, cancellationToken])!;
            var result = await task;
            logger.LogInformation("{Kind} {Request} done in {Elapsed} ms", kind, request.GetType().Name, stopwatch.ElapsedMilliseconds);
            return result;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}

public static class CqrsRegistration
{
    /// <summary>Registers every ICommandHandler / IQueryHandler found in the assembly.</summary>
    public static IServiceCollection AddHandlers(this IServiceCollection services, Assembly assembly)
    {
        var handlerInterfaces = new[] { typeof(ICommandHandler<,>), typeof(IQueryHandler<,>) };

        foreach (var type in assembly.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false }))
        {
            foreach (var contract in type.GetInterfaces()
                         .Where(i => i.IsGenericType && handlerInterfaces.Contains(i.GetGenericTypeDefinition())))
            {
                services.AddScoped(contract, type);
            }
        }

        return services;
    }
}

/// <summary>Business rule violated -> HTTP 400.</summary>
public class DomainException(string message) : Exception(message);

/// <summary>Aggregate does not exist -> HTTP 404.</summary>
public sealed class NotFoundException(string message) : DomainException(message);
