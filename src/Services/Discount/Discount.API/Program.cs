using Common.Logging;
using Discount.Core;
using Discount.Core.Repositories;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => c.SwaggerDoc("v1", new OpenApiInfo { Title = "Discount.API", Version = "v1" }));

builder.Services.AddScoped<IDiscountRepository, DiscountRepository>();

builder.Services.AddHealthChecks()
    .AddNpgSql(
        builder.Configuration["DatabaseSettings:ConnectionString"]!,
        name: "postgres",
        failureStatus: HealthStatus.Unhealthy);

var app = builder.Build();

app.MigrateDiscountDatabase();

app.UseServiceDefaults();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "Discount.API v1"));
}

app.UseAuthorization();
app.MapControllers();
app.MapDefaultHealthEndpoints();

app.Run();
