using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Session.Cqrs.Application;
using Session.Cqrs.Domain;
using Session.Cqrs.Infrastructure;
using Session.Cqrs.Storage;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ProjectionOptions>(builder.Configuration.GetSection("Projection"));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddSingleton<OrderWriteStore>();
builder.Services.AddSingleton<OrderReadStore>();
builder.Services.AddSingleton<EventBus>();
builder.Services.AddSingleton<ProjectionStats>();
builder.Services.AddHostedService<ProjectionWorker>();

builder.Services.AddScoped<Dispatcher>();
builder.Services.AddHandlers(typeof(Program).Assembly);

builder.Services.AddExceptionHandler<DomainExceptionHandler>();
builder.Services.AddProblemDetails();

var app = builder.Build();
app.UseExceptionHandler();

// ------------------------------------------------------------------------------------------ COMMAND endpoints
app.MapPost("/orders", async (PlaceOrderRequest request, Dispatcher dispatcher, CancellationToken ct) =>
{
    var id = await dispatcher.Send(new PlaceOrderCommand(request.Customer, request.Lines), ct);

    // 202 Accepted: "I have recorded your intent". The read side will catch up.
    return Results.Accepted($"/orders/{id}", new
    {
        orderId = id,
        note = "Command accepted. The read model is updated asynchronously: GET /orders/{id} may answer 404 for a moment.",
    });
});

app.MapPost("/orders/{id:guid}/cancel", async (Guid id, CancelRequest? request, Dispatcher dispatcher, CancellationToken ct) =>
{
    var version = await dispatcher.Send(new CancelOrderCommand(id, request?.Reason), ct);
    return Results.Accepted(value: new { orderId = id, writeModelVersion = version });
});

// ------------------------------------------------------------------------------------------ QUERY endpoints
app.MapGet("/orders/{id:guid}", async (Guid id, Dispatcher dispatcher, EventBus bus, CancellationToken ct) =>
{
    var summary = await dispatcher.Ask(new GetOrderQuery(id), ct);
    return summary is null
        ? Results.NotFound(new { message = "Not in the read model (yet). Either the id is wrong or the projection has not caught up.", pendingEvents = bus.Pending })
        : Results.Ok(summary);
});

app.MapGet("/orders", async (OrderStatus? status, string? customer, Dispatcher dispatcher, CancellationToken ct) =>
    Results.Ok(await dispatcher.Ask(new ListOrdersQuery(status, customer), ct)));

// ------------------------------------------------------------------------------------------ debugging helpers
// Compare both sides of the same order: the write model is immediately right, the read model catches up.
app.MapGet("/debug/write-side/{id:guid}", (Guid id, OrderWriteStore store) =>
    store.Get(id) is { } order
        ? Results.Ok(new { order.Id, order.Customer, status = order.Status.ToString(), order.Version, order.Lines })
        : Results.NotFound());

app.MapGet("/debug/projection", (EventBus bus, ProjectionStats stats, Microsoft.Extensions.Options.IOptionsMonitor<ProjectionOptions> options) =>
    Results.Ok(new { pendingEvents = bus.Pending, processedEvents = stats.Processed, artificialLagMs = options.CurrentValue.LagMs }));

app.Run();

public sealed record PlaceOrderRequest(string Customer, IReadOnlyList<OrderLine> Lines);

public sealed record CancelRequest(string? Reason);

/// <summary>Business rule problems become 400 / 404 ProblemDetails, never a 500.</summary>
public sealed class DomainExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not DomainException domain)
        {
            return false;
        }

        var status = domain is NotFoundException ? StatusCodes.Status404NotFound : StatusCodes.Status400BadRequest;
        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(new ProblemDetails { Status = status, Title = "Business rule violated", Detail = domain.Message }, cancellationToken);
        return true;
    }
}
