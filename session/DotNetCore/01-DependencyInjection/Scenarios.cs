using Microsoft.Extensions.DependencyInjection;
using Session.Shared;

namespace Session.DependencyInjection;

public static class Scenarios
{
    // =========================================================================================== 1
    public static Task Lifetimes()
    {
        var services = new ServiceCollection();
        services.AddTransient<TransientService>();
        services.AddScoped<ScopedService>();
        services.AddSingleton<SingletonService>();

        using var provider = services.BuildServiceProvider();

        // In ASP.NET Core one scope == one HTTP request.
        for (var request = 1; request <= 2; request++)
        {
            using var scope = provider.CreateScope();
            Demo.Step($"Request {request} (one scope)");
            for (var resolve = 1; resolve <= 2; resolve++)
            {
                Demo.Info($"  resolve {resolve}:  transient={scope.ServiceProvider.GetRequiredService<TransientService>()}  " +
                          $"scoped={scope.ServiceProvider.GetRequiredService<ScopedService>()}  " +
                          $"singleton={scope.ServiceProvider.GetRequiredService<SingletonService>()}");
            }
        }

        Demo.Lesson("Pick the lifetime that matches how long the data should live. Never let a singleton hold a scoped DbContext.");
        return Task.CompletedTask;
    }

    // =========================================================================================== 2
    public static Task CaptiveDependency()
    {
        Demo.Step("A) Cache (singleton) keeps a DbContext — validation OFF: bug is silent");
        var lax = new ServiceCollection();
        lax.AddScoped<FakeDbContext>();
        lax.AddSingleton<CaptiveCache>();
        using (var provider = lax.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = false }))
        {
            for (var request = 1; request <= 3; request++)
            {
                using var scope = provider.CreateScope();
                var cache = scope.ServiceProvider.GetRequiredService<CaptiveCache>();
                var db = scope.ServiceProvider.GetRequiredService<FakeDbContext>();
                Demo.Warn($"  request {request}: this request's db = {db}, but the singleton still holds {cache.Db}  ({cache.Db.LoadedFor})");
            }
        }

        Demo.Step("B) Same bug with validation ON (Development default) — fails immediately");
        var strict = new ServiceCollection();
        strict.AddScoped<FakeDbContext>();
        strict.AddSingleton<CaptiveCache>();
        using (var provider = strict.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false }))
        {
            try
            {
                using var scope = provider.CreateScope();
                scope.ServiceProvider.GetRequiredService<CaptiveCache>();
            }
            catch (InvalidOperationException ex)
            {
                Demo.Good($"  {ex.Message}");
            }
        }

        Demo.Step("C) Fix: open a short scope each time you need the DbContext");
        var fixedServices = new ServiceCollection();
        fixedServices.AddScoped<FakeDbContext>();
        fixedServices.AddSingleton<CorrectCache>();
        using (var provider = fixedServices.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }))
        {
            var cache = provider.GetRequiredService<CorrectCache>();
            Demo.Good($"  lookup 1 used {cache.Lookup()}");
            Demo.Good($"  lookup 2 used {cache.Lookup()}   (a new context each time, disposed at the end of the using)");
        }

        Demo.Lesson("Singleton + scoped DbContext = stale/disposed context. Use IServiceScopeFactory, keep ValidateScopes on in Dev.");
        return Task.CompletedTask;
    }

    // =========================================================================================== 3
    public static Task Disposal()
    {
        Demo.Step("The container disposes what IT created, when the owning scope/provider is disposed");
        var services = new ServiceCollection();
        services.AddScoped<ScopedService>();
        services.AddTransient<TransientService>();
        var own = new SingletonService();
        services.AddSingleton(own);                       // YOU created it, so the container will NOT dispose it

        var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ScopedService>();
            scope.ServiceProvider.GetRequiredService<TransientService>();
            Demo.Info("  leaving the scope ...");
        }

        Demo.Step("Transient IDisposable resolved from the ROOT provider is held until the app shuts down (a leak in a long-running app)");
        var leaked = provider.GetRequiredService<TransientService>();
        Demo.Info($"  resolved {leaked} from root; nothing disposes it yet (Disposed = {leaked.Disposed})");

        Demo.Info("  disposing the root provider ...");
        provider.Dispose();
        Demo.Info($"  the instance we registered ourselves: Disposed = {own.Disposed}  (we own it)");

        Demo.Lesson("The container disposes what it created. Resolve scoped/transient inside a scope, not from the root in a loop.");
        return Task.CompletedTask;
    }

    // =========================================================================================== 4
    public static Task KeyedAndMultiple()
    {
        var services = new ServiceCollection();
        services.AddKeyedSingleton<IPaymentGateway, StripeGateway>("stripe");
        services.AddKeyedSingleton<IPaymentGateway, PaypalGateway>("paypal");
        services.AddSingleton<CheckoutService>();

        // Multiple unkeyed registrations of one interface.
        services.AddSingleton<IPaymentGateway, StripeGateway>();
        services.AddSingleton<IPaymentGateway, PaypalGateway>();

        using var provider = services.BuildServiceProvider();

        Demo.Step("Keyed services (.NET 8+)");
        Demo.Info($"  GetRequiredKeyedService(\"stripe\") -> {provider.GetRequiredKeyedService<IPaymentGateway>("stripe").Name}");
        Demo.Info($"  {provider.GetRequiredService<CheckoutService>().Describe()}   (via [FromKeyedServices(\"paypal\")])");

        Demo.Step("Several registrations of the same interface (not keyed)");
        Demo.Info($"  GetRequiredService<IPaymentGateway>()       -> {provider.GetRequiredService<IPaymentGateway>().Name}   (LAST registration wins)");
        Demo.Info($"  GetServices<IPaymentGateway>()              -> {string.Join(", ", provider.GetServices<IPaymentGateway>().Select(g => g.Name))}   (all, in registration order)");

        Demo.Lesson("Last registration wins for GetService. Use IEnumerable or keyed services for multiple implementations.");
        return Task.CompletedTask;
    }

    // =========================================================================================== 5
    public static Task DecoratorAndGenerics()
    {
        var services = new ServiceCollection();
        services.AddScoped<OrderService>();
        services.AddScoped<IOrderService>(sp => new LoggingOrderService(sp.GetRequiredService<OrderService>()));   // decorator by hand
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));                                          // open generic

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Demo.Step("Decorator: callers ask for IOrderService and transparently get the logging wrapper");
        scope.ServiceProvider.GetRequiredService<IOrderService>().Place("keyboard");

        Demo.Step("Open generic registration: ONE line serves every IRepository<T>");
        Demo.Info($"  {scope.ServiceProvider.GetRequiredService<IRepository<string>>().Describe()}");
        Demo.Info($"  {scope.ServiceProvider.GetRequiredService<IRepository<OrderService>>().Describe()}");

        Demo.Lesson("Decorators and open generics are normal DI patterns — wrap behaviour without changing callers.");
        return Task.CompletedTask;
    }
}
