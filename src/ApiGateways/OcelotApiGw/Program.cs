using Common.Logging;
using Ocelot.DependencyInjection;
using Ocelot.Middleware;

var builder = WebApplication.CreateBuilder(args);

// ocelot.json            -> docker-compose / Kubernetes service names (default)
// ocelot.{profile}.json  -> e.g. Ocelot__Profile=local for services started with `dotnet run`
var profile = builder.Configuration["Ocelot:Profile"];
var routesFile = string.IsNullOrWhiteSpace(profile) ? "ocelot.json" : $"ocelot.{profile}.json";
builder.Configuration.AddJsonFile(routesFile, optional: false, reloadOnChange: true);

builder.AddServiceDefaults();

builder.Services.AddOcelot(builder.Configuration);
builder.Services.AddHealthChecks();

// Only needed when a browser calls the gateway directly. The bundled Next.js UI talks to it server-side.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    if (allowedOrigins.Length > 0)
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithExposedHeaders(CorrelationContext.HeaderName);
    }
}));

var app = builder.Build();

app.Logger.LogInformation("Loading gateway routes from {RoutesFile}", routesFile);

app.UseServiceDefaults();
app.UseCors();

// Ocelot is terminal middleware, so the health endpoints must be mapped before it.
app.UseRouting();
#pragma warning disable ASP0014 // top-level registration would run after the terminal Ocelot middleware
app.UseEndpoints(endpoints => endpoints.MapDefaultHealthEndpoints());
#pragma warning restore ASP0014

// Ocelot's rate limiting (Basket/Checkout) rejects requests that carry no client id. Callers that do not send
// one (curl, Swagger, other services) are identified by their address instead of failing with a 500.
const string clientIdHeader = "Oc-Client"; // default of Ocelot's RateLimitOptions.ClientIdHeader
app.Use((context, next) =>
{
    if (!context.Request.Headers.ContainsKey(clientIdHeader))
    {
        context.Request.Headers[clientIdHeader] = context.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
    }

    return next();
});

await app.UseOcelot();

app.Run();
