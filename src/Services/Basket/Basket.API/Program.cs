using Basket.API.GrpcServices;
using Basket.API.Repositories;
using Basket.API.Repositories.Interfaces;
using Common.Logging;
using Common.Logging.Messaging;
using Discount.Grpc.Protos;
using MassTransit;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;

// Required for gRPC over plain HTTP/2 (h2c) inside the cluster / docker network.
AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => c.SwaggerDoc("v1", new OpenApiInfo { Title = "Basket.API", Version = "v1" }));

// Redis
var redisConnection = builder.Configuration.GetValue<string>("CacheSettings:ConnectionString")!;
builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redisConnection);
builder.Services.AddScoped<IBasketRepository, BasketRepository>();

builder.Services.AddAutoMapper(cfg => cfg.AddMaps(typeof(Program).Assembly));

// gRPC client -> Discount.Grpc (correlation id travels as an HTTP/2 header)
builder.Services
    .AddGrpcClient<DiscountProtoService.DiscountProtoServiceClient>(o =>
        o.Address = new Uri(builder.Configuration["GrpcSettings:DiscountUrl"]!))
    .AddCorrelationAndLogging();
builder.Services.AddScoped<DiscountGrpcService>();

// MassTransit -> RabbitMQ (correlation id travels as a message header)
builder.Services.AddMassTransit(config =>
{
    config.UsingRabbitMq((ctx, cfg) =>
    {
        cfg.Host(builder.Configuration["EventBusSettings:HostAddress"]);
        cfg.UseCorrelationId(ctx);
    });
});

builder.Services.AddHealthChecks()
    .AddRedis(redisConnection, "redis", HealthStatus.Unhealthy);

var app = builder.Build();

app.UseServiceDefaults();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "Basket.API v1"));
}

app.UseAuthorization();
app.MapControllers();
app.MapDefaultHealthEndpoints();

app.Run();
