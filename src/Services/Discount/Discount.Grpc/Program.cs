using Common.Logging;
using Discount.Core;
using Discount.Core.Repositories;
using Discount.Grpc.Services;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddScoped<IDiscountRepository, DiscountRepository>();
builder.Services.AddAutoMapper(cfg => cfg.AddMaps(typeof(Program).Assembly));
builder.Services.AddGrpc(options => options.EnableDetailedErrors = builder.Environment.IsDevelopment());

builder.Services.AddHealthChecks()
    .AddNpgSql(
        builder.Configuration["DatabaseSettings:ConnectionString"]!,
        name: "postgres",
        failureStatus: HealthStatus.Unhealthy);

var app = builder.Build();

app.MigrateDiscountDatabase();

app.UseServiceDefaults();

app.MapGrpcService<DiscountService>();
app.MapDefaultHealthEndpoints();
app.MapGet("/", () => "Communication with gRPC endpoints must be made through a gRPC client.");

app.Run();
