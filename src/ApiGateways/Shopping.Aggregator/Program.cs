using Common.Logging;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Shopping.Aggregator.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

string Setting(string key) => builder.Configuration[$"ApiSettings:{key}"]
    ?? throw new InvalidOperationException($"ApiSettings:{key} is not configured.");

// Retry / circuit breaker / timeout come from the standard resilience handler (outermost);
// correlation propagation + per-attempt logging sit inside it so every retry is visible in the logs.
void AddDownstreamClient<TClient, TImplementation>(string baseAddress)
    where TClient : class
    where TImplementation : class, TClient
{
    var client = builder.Services.AddHttpClient<TClient, TImplementation>(c => c.BaseAddress = new Uri(baseAddress));
    client.AddStandardResilienceHandler();
    client.AddCorrelationAndLogging();
}

AddDownstreamClient<ICatalogService, CatalogService>(Setting("CatalogUrl"));
AddDownstreamClient<IBasketService, BasketService>(Setting("BasketUrl"));
AddDownstreamClient<IOrderService, OrderService>(Setting("OrderingUrl"));

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => c.SwaggerDoc("v1", new OpenApiInfo { Title = "Shopping.Aggregator", Version = "v1" }));

// /hc reports on every downstream service so the UI dashboard (via the gateway) can show the state of the whole system.
var health = builder.Services.AddHealthChecks()
    .AddUrlGroup(new Uri($"{Setting("CatalogUrl")}/hc"), "catalog-api", HealthStatus.Unhealthy)
    .AddUrlGroup(new Uri($"{Setting("BasketUrl")}/hc"), "basket-api", HealthStatus.Unhealthy)
    .AddUrlGroup(new Uri($"{Setting("OrderingUrl")}/hc"), "ordering-api", HealthStatus.Unhealthy);

if (builder.Configuration["ApiSettings:DiscountUrl"] is { Length: > 0 } discountUrl)
{
    health.AddUrlGroup(new Uri($"{discountUrl}/hc"), "discount-api", HealthStatus.Unhealthy);
}

if (builder.Configuration["ApiSettings:DiscountGrpcHealthUrl"] is { Length: > 0 } grpcHealthUrl)
{
    health.AddUrlGroup(new Uri($"{grpcHealthUrl}/hc"), "discount-grpc", HealthStatus.Unhealthy);
}

var app = builder.Build();

app.UseServiceDefaults();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "Shopping.Aggregator v1"));
}

app.UseAuthorization();
app.MapControllers();
app.MapDefaultHealthEndpoints();

app.Run();
