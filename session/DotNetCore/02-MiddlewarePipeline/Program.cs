using Microsoft.AspNetCore.RateLimiting;
using Session.MiddlewarePipeline;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<DatabaseState>();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();        // handlers run in registration order,
builder.Services.AddExceptionHandler<UnhandledExceptionHandler>();     // first one that returns true wins

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("fixed", limiter =>
    {
        limiter.PermitLimit = 3;
        limiter.Window = TimeSpan.FromSeconds(10);
        limiter.QueueLimit = 0;
    });
    options.OnRejected = (context, _) =>
    {
        context.HttpContext.Response.Headers.RetryAfter = "10";
        return ValueTask.CompletedTask;
    };
});

builder.Services.AddRequestTimeouts(options => options.AddPolicy("short", TimeSpan.FromSeconds(1)));

var app = builder.Build();

// =====================================================================================================================
// THE PIPELINE. Requests flow DOWN this list; responses flow back UP. ORDER IS BEHAVIOUR.
// =====================================================================================================================
app.UseExceptionHandler();                       // 1. outermost: catches exceptions from everything below
app.UseMiddleware<TimingMiddleware>();           // 2. measures everything below it (including the limiter and the endpoint)
app.UseRateLimiter();                            // 3. reject early, before doing real work
app.UseRequestTimeouts();                        // 4. attach the per-endpoint timeout (see .WithRequestTimeout)
app.UseMiddleware<GatekeeperMiddleware>();       // 5. can short-circuit

// Inline middleware: the same thing as a class, written as a lambda.
app.Use(async (context, next) =>
{
    Pipeline.Mark(context, "Inline B: before");
    app.Logger.LogInformation("inline B: going in");
    await next(context);
    app.Logger.LogInformation("inline B: coming back out (status {Status})", context.Response.StatusCode);
});

// ------------------------------------------------------------------------------------------------ endpoints
app.MapGet("/trace", (HttpContext context) =>
{
    Pipeline.Mark(context, "Endpoint");
    return Results.Ok(new
    {
        note = "The order middleware ran in. Check the console for the 'coming back out' lines (reverse order).",
        pipeline = Pipeline.Get(context),
    });
});

// Try with header  X-Block: 1  to see the short circuit.

app.MapGet("/boom", () => { throw new InvalidOperationException("secret database password is hunter2"); });   // must NOT leak to the client

app.MapGet("/boom/domain", () => { throw new DomainException("Cannot ship an empty order."); });

app.MapGet("/limited", () => Results.Ok(new { message = "allowed", at = DateTime.Now.ToString("HH:mm:ss") }))
   .RequireRateLimiting("fixed");     // 3 requests per 10 seconds, the 4th gets 429

app.MapGet("/slow", async (int? ms, CancellationToken ct) =>
    {
        await Task.Delay(ms ?? 3000, ct);          // the request-timeout policy cancels this token after 1 s
        return Results.Ok(new { waited = ms ?? 3000 });
    })
    .WithRequestTimeout("short");

app.MapPost("/orders", (CreateOrderRequest request) => Results.Created("/orders/1", new { id = 1, request.Customer, request.Quantity }))
   .AddEndpointFilter(async (context, next) =>        // endpoint filter: runs only for THIS endpoint, sees the bound arguments
   {
       var request = context.GetArgument<CreateOrderRequest>(0);
       var errors = new Dictionary<string, string[]>();
       if (string.IsNullOrWhiteSpace(request.Customer)) errors["customer"] = ["Customer is required."];
       if (request.Quantity <= 0) errors["quantity"] = ["Quantity must be greater than zero."];

       return errors.Count > 0 ? Results.ValidationProblem(errors) : await next(context);
   });

// Health checks: 'live' = is the process up (restart me if not); 'ready' = can I serve traffic (stop sending me requests if not).
app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new() { Predicate = check => check.Tags.Contains("ready") });

app.MapPost("/debug/db/{state}", (string state, DatabaseState db) =>
{
    db.Up = state.Equals("up", StringComparison.OrdinalIgnoreCase);
    return Results.Ok(new { databaseUp = db.Up });
});

app.Run();

public partial class Program;
