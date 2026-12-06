using Common.Logging;
using Common.Logging.Messaging;
using EventBus.Messages.Common;
using MassTransit;
using Microsoft.OpenApi;
using Ordering.API.EventBusConsumer;
using Ordering.API.Extensions;
using Ordering.Application;
using Ordering.Infrastructure;
using Ordering.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// Service specific handler first, the generic one (registered by AddServiceDefaults) is the fallback.
builder.Services.AddExceptionHandler<OrderingExceptionHandler>();
builder.AddServiceDefaults();

builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices(builder.Configuration);

// MassTransit -> RabbitMQ
builder.Services.AddMassTransit(config =>
{
    config.AddConsumer<BasketCheckoutConsumer>();

    config.UsingRabbitMq((ctx, cfg) =>
    {
        cfg.Host(builder.Configuration["EventBusSettings:HostAddress"]);
        cfg.UseCorrelationId(ctx);

        cfg.ReceiveEndpoint(EventBusConstants.BasketCheckoutQueue, endpoint =>
        {
            // transient failures (e.g. SQL Server restarting) are retried, then the message is moved to the _error queue
            endpoint.UseMessageRetry(retry => retry.Exponential(5, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(2)));
            endpoint.ConfigureConsumer<BasketCheckoutConsumer>(ctx);
        });
    });
});

builder.Services.AddAutoMapper(cfg => cfg.AddMaps(typeof(Program).Assembly));

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => c.SwaggerDoc("v1", new OpenApiInfo { Title = "Ordering.API", Version = "v1" }));

builder.Services.AddHealthChecks().AddDbContextCheck<OrderContext>("sqlserver");

var app = builder.Build();

await app.MigrateDatabaseAsync<OrderContext>(async (context, services) =>
{
    var logger = services.GetRequiredService<ILogger<OrderContextSeed>>();
    await OrderContextSeed.SeedAsync(context, logger);
});

app.UseServiceDefaults();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "Ordering.API v1"));
}

app.UseAuthorization();
app.MapControllers();
app.MapDefaultHealthEndpoints();

app.Run();
