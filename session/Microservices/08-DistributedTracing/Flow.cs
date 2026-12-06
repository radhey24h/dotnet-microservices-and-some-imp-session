using System.Diagnostics;

namespace Session.DistributedTracing;

public sealed record FlowOptions(bool Propagate = true, bool Baggage = true, bool FailOrdering = false);

/// <summary>
/// A checkout that crosses four "services": Gateway -> Basket -> Catalog (x2) and Gateway -> Ordering.
/// The "network" is a dictionary of headers; each service runs in its own Task with no ambient Activity, like a separate process.
/// </summary>
public sealed class CheckoutFlow(FlowOptions options)
{
    public async Task<string> CheckoutAsync(string user)
    {
        using var root = Telemetry.Gateway.StartActivity("POST /checkout", ActivityKind.Server);
        root?.SetTag("user", user);
        root?.AddBaggage("user.id", user);          // baggage = key/values that travel with the request to EVERY downstream service
        root?.AddBaggage("tenant", "acme");
        TraceLog.Write("gateway", $"checkout received for {user}");

        try
        {
            var basket = await CallAsync(Telemetry.Gateway, "GET /basket/{user}", h => BasketServerAsync(h, user));
            var order = await CallAsync(Telemetry.Gateway, "POST /orders", OrderingServerAsync);

            root?.SetStatus(ActivityStatusCode.Ok);
            TraceLog.Write("gateway", $"checkout done ({basket}, {order})");
            return "201";
        }
        catch (Exception ex)
        {
            root?.SetStatus(ActivityStatusCode.Error, ex.Message);
            root?.AddException(ex);
            TraceLog.Write("gateway", $"checkout FAILED: {ex.Message}");   // <-- the log line you would get paged about; the trace id leads you to the cause
            return "502";
        }
    }

    // ----------------------------------------------------------------------------------------------- "HTTP"
    private async Task<string> CallAsync(ActivitySource caller, string route, Func<Dictionary<string, string>, Task<string>> server)
    {
        var span = caller.StartActivity($"HTTP {route}", ActivityKind.Client);
        return await Telemetry.InSpan(span, async () =>
        {
            var headers = new Dictionary<string, string>();
            if (options.Propagate)
            {
                Propagation.Inject(span, headers, options.Baggage);       // <-- breakpoint: see what goes on the wire
            }

            // Task.Run + no ambient Activity inside the server = behaves like a different process.
            return await Task.Run(() =>
            {
                Activity.Current = null;
                return server(headers);
            });
        });
    }

    // ----------------------------------------------------------------------------------------------- services
    private async Task<string> BasketServerAsync(Dictionary<string, string> headers, string user)
    {
        var span = Propagation.StartServerSpan(Telemetry.Basket, "GET /basket/{user}", headers);
        return await Telemetry.InSpan(span, async () =>
        {
            TraceLog.Write("basket", $"loading basket of {user}");
            using (var redis = Telemetry.Basket.StartActivity("redis GET", ActivityKind.Client))
            {
                redis?.SetTag("db.system", "redis");
                await Task.Delay(15);
            }

            foreach (var sku in new[] { "KB-1", "KB-2" })
            {
                await CallAsync(Telemetry.Basket, $"GET /products/{sku}", h => CatalogServerAsync(h, sku));
            }

            return "basket: 2 items";
        });
    }

    private async Task<string> CatalogServerAsync(Dictionary<string, string> headers, string sku)
    {
        var span = Propagation.StartServerSpan(Telemetry.Catalog, "GET /products/{id}", headers);
        return await Telemetry.InSpan(span, async () =>
        {
            span?.SetTag("product.id", sku);
            var tenant = Activity.Current?.GetBaggageItem("tenant") ?? "(baggage not received)";
            TraceLog.Write("catalog", $"product {sku}, tenant from baggage: {tenant}");
            await Task.Delay(sku == "KB-2" ? 90 : 20);                 // KB-2 is the slow one: visible in the durations
            return "product";
        });
    }

    private async Task<string> OrderingServerAsync(Dictionary<string, string> headers)
    {
        var span = Propagation.StartServerSpan(Telemetry.Ordering, "POST /orders", headers);
        return await Telemetry.InSpan(span, async () =>
        {
            TraceLog.Write("ordering", "creating order");

            var db = Telemetry.Ordering.StartActivity("INSERT orders", ActivityKind.Client);
            return await Telemetry.InSpan(db, async () =>
            {
                db?.SetTag("db.system", "sqlserver");
                await Task.Delay(30);
                if (options.FailOrdering)
                {
                    throw new TimeoutException("SQL command timeout after 30s (deadlock victim)");
                }

                return "order created";
            });
        });
    }
}
