using Microsoft.Extensions.DependencyInjection;
using Session.Shared;

namespace Session.DependencyInjection;

/// <summary>Every instance gets an id so you can SEE when the container creates a new one or reuses one.</summary>
public abstract class Tracked : IDisposable
{
    private static int _counter;

    protected Tracked() => Id = Interlocked.Increment(ref _counter);

    public int Id { get; }

    public bool Disposed { get; private set; }

    public void Dispose()
    {
        Disposed = true;
        Demo.Info($"      (disposed {GetType().Name}#{Id})");
    }

    public override string ToString() => $"{GetType().Name}#{Id}";
}

public sealed class TransientService : Tracked;

public sealed class ScopedService : Tracked;

public sealed class SingletonService : Tracked;

/// <summary>Looks like a DbContext: per-request state that must NOT live longer than the request.</summary>
public sealed class FakeDbContext : Tracked
{
    public string LoadedFor { get; } = $"loaded at {DateTime.Now:HH:mm:ss.fff}";
}

/// <summary>BUG: a singleton that takes a scoped dependency in its constructor ("captive dependency").</summary>
public sealed class CaptiveCache(FakeDbContext db)
{
    public FakeDbContext Db { get; } = db;
}

/// <summary>FIX: a singleton asks for a scope when it needs scoped services.</summary>
public sealed class CorrectCache(IServiceScopeFactory scopes)
{
    public string Lookup()
    {
        using var scope = scopes.CreateScope();                       // a fresh scope == a fresh FakeDbContext, disposed right after
        return scope.ServiceProvider.GetRequiredService<FakeDbContext>().ToString();
    }
}

public interface IPaymentGateway
{
    string Name { get; }
}

public sealed class StripeGateway : IPaymentGateway { public string Name => "Stripe"; }

public sealed class PaypalGateway : IPaymentGateway { public string Name => "PayPal"; }

public sealed class CheckoutService([FromKeyedServices("paypal")] IPaymentGateway gateway)
{
    public string Describe() => $"CheckoutService pays through {gateway.Name}";
}

public interface IOrderService
{
    string Place(string item);
}

public sealed class OrderService : IOrderService
{
    public string Place(string item) => $"order for {item}";
}

/// <summary>Cross-cutting behaviour added by wrapping, without touching OrderService (the decorator pattern).</summary>
public sealed class LoggingOrderService(IOrderService inner) : IOrderService
{
    public string Place(string item)
    {
        Demo.Info($"      [decorator] before Place({item})");
        var result = inner.Place(item);
        Demo.Info($"      [decorator] after: {result}");
        return result;
    }
}

public interface IRepository<T>
{
    string Describe();
}

public sealed class Repository<T> : IRepository<T>
{
    public string Describe() => $"Repository<{typeof(T).Name}>";
}
