using Session.Idempotency;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<PaymentOptions>(builder.Configuration.GetSection("Payments"));
builder.Services.AddSingleton<PaymentProcessor>();
builder.Services.AddSingleton<IdempotencyStore>();
builder.Services.AddProblemDetails();

var app = builder.Build();

// --------------------------------------------------------------------------------------------------------------
// 1) NAIVE: every call moves money. A client retry (timeout, double click, gateway retry) = double charge.
// --------------------------------------------------------------------------------------------------------------
app.MapPost("/payments/naive", async (ChargeRequest request, PaymentProcessor processor, CancellationToken ct) =>
{
    var payment = await processor.ChargeAsync(request.OrderId, request.Amount, ct);
    return TypedResults.Created($"/payments/{payment.PaymentId}", payment);
});

// --------------------------------------------------------------------------------------------------------------
// 2) IDEMPOTENCY KEY: the client invents a unique key per *intent* and sends it on every retry of that intent.
//    (This is what Stripe, Adyen, PayPal, ... do.) The filter does all the work; the handler stays naive.
// --------------------------------------------------------------------------------------------------------------
app.MapPost("/payments", async (ChargeRequest request, PaymentProcessor processor, CancellationToken ct) =>
    {
        var payment = await processor.ChargeAsync(request.OrderId, request.Amount, ct);
        return TypedResults.Created($"/payments/{payment.PaymentId}", payment);
    })
    .AddEndpointFilter<IdempotencyFilter>();

// --------------------------------------------------------------------------------------------------------------
// 3) NATURALLY IDEMPOTENT: PUT to an address the client chose (the order id). Doing it twice has the same effect as once.
//    Often the best design: no key store needed.
// --------------------------------------------------------------------------------------------------------------
app.MapPut("/orders/{orderId}/payment", async (string orderId, decimal amount, PaymentProcessor processor, CancellationToken ct) =>
{
    if (processor.Payments.FirstOrDefault(p => p.OrderId == orderId) is { } existing)
    {
        return Results.Ok(existing);                    // already paid: same answer, no second charge
    }

    var payment = await processor.ChargeAsync(orderId, amount, ct);
    return Results.Ok(payment);
});

// --------------------------------------------------------------------------------------------------------------
// Debug helpers
// --------------------------------------------------------------------------------------------------------------
app.MapGet("/payments", (PaymentProcessor processor, IdempotencyStore store) => Results.Ok(new
{
    chargesMade = processor.Payments.Count,
    totalMoved = processor.Payments.Sum(p => p.Amount),
    idempotencyKeysStored = store.Count,
    payments = processor.Payments,
}));

app.MapPost("/debug/reset", (PaymentProcessor processor, IdempotencyStore store) =>
{
    processor.Reset();
    store.Reset();
    return Results.NoContent();
});

app.Run();

public partial class Program;
