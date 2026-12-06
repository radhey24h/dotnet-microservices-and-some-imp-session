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

        Demo.Lesson("Transient: new every time. Scoped: one per scope (= per HTTP request), shared inside it. Singleton: one for the whole app. Rule: a service may only depend on services with the SAME or LONGER lifetime.");
        return Task.CompletedTask;
    }

    // =========================================================================================== 2
    public static Task CaptiveDependency()
    {
        Demo.Step("A) validation OFF: the bug is silent");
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

        Demo.Step("B) validation ON (default in Development): fails fast at resolve time");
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

        Demo.Step("C) the fix: the singleton opens its own short-lived scope");
        var fixedServices = new ServiceCollection();
        fixedServices.AddScoped<FakeDbContext>();
        fixedServices.AddSingleton<CorrectCache>();
        using (var provider = fixedServices.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }))
        {
            var cache = provider.GetRequiredService<CorrectCache>();
            Demo.Good($"  lookup 1 used {cache.Lookup()}");
            Demo.Good($"  lookup 2 used {cache.Lookup()}   (a new context each time, disposed at the end of the using)");
        }

        Demo.Lesson("A captive dependency keeps a per-request object (DbContext!) alive forever: stale data, not thread-safe, memory leak. Keep ValidateScopes/ValidateOnBuild on in Development and use IServiceScopeFactory in singletons and BackgroundServices.");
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

        Demo.Lesson("Dispose rules: the container disposes only instances it created. Resolve transients/scoped inside a scope, never from the root provider in a loop (each call is retained until shutdown). Never dispose things you got from DI yourself.");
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

        Demo.Lesson("Last registration wins for a single resolve; inject IEnumerable<T> to get all (strategy/plugin pattern). Use keyed services instead of 'factory + switch' for named implementations.");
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

        Demo.Lesson("The built-in container is deliberately small: factory lambdas give you decorators and conditional wiring; Scrutor adds assembly scanning and AddDecorator if you want less boilerplate.");
        return Task.CompletedTask;
    }
}
