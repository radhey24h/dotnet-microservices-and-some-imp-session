using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Session.Shared;

namespace Session.Resilience;

/// <summary>
/// The "inventory service" we call. Instead of a real server it is an HttpMessageHandler whose behaviour we
/// control per scenario (healthy / failing / slow ...). The HttpClient + resilience pipeline in front of it are real.
/// </summary>
public sealed class FakeDownstream : HttpMessageHandler
{
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    /// <summary>(call number, cancellation token) -> response. Throw or delay to simulate trouble.</summary>
    public Func<int, CancellationToken, Task<HttpResponseMessage>> Behavior { get; set; } = (_, _) => Task.FromResult(Ok());

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var number = Interlocked.Increment(ref _calls);
        var response = await Behavior(number, cancellationToken);   // <-- breakpoint: every real attempt that reaches the service
        Demo.Log("inventory-svc", $"attempt #{number} answered {(int)response.StatusCode}");
        return response;
    }

    public static HttpResponseMessage Ok() => new(HttpStatusCode.OK) { Content = new StringContent("""{"sku":"KB-1","stock":42}""") };

    public static HttpResponseMessage Unavailable() => new(HttpStatusCode.ServiceUnavailable);
}

public static class Clients
{
    /// <summary>Builds an HttpClient exactly like an ASP.NET Core app would: IHttpClientFactory + a resilience pipeline.</summary>
    public static HttpClient Create(FakeDownstream downstream, Action<ResiliencePipelineBuilder<HttpResponseMessage>>? pipeline = null)
    {
        var services = new ServiceCollection();
        var builder = services
            .AddHttpClient("inventory", client => client.BaseAddress = new Uri("http://inventory.local"))
            .ConfigurePrimaryHttpMessageHandler(() => downstream);

        if (pipeline is not null)
        {
            // Strategies run in the order they are added: first = outermost, last = closest to the network.
            builder.AddResilienceHandler("demo", pipeline);
        }

        return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>().CreateClient("inventory");
    }

    /// <summary>One business call, printed with its outcome and duration.</summary>
    public static async Task<string> CallAsync(HttpClient client, string label)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var response = await client.GetAsync("/stock/KB-1");
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync();
            Demo.Good($"  {label}: OK in {stopwatch.ElapsedMilliseconds} ms -> {body}");
            return "ok";
        }
        catch (Exception ex)
        {
            Demo.Warn($"  {label}: FAILED in {stopwatch.ElapsedMilliseconds} ms -> {ex.GetType().Name}");
            return ex.GetType().Name;
        }
    }
}
