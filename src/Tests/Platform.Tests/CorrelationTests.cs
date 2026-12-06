using System.Net;
using System.Text.Json;
using Common.Logging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Platform.Tests;

public class CorrelationTests
{
    [Theory]
    [InlineData("abc-123", true)]
    [InlineData("0af7651916cd43dd8448eb211c80319c", true)]
    [InlineData("order:42_retry.1", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("has space", false)]
    [InlineData("line\nbreak", false)]
    [InlineData("<script>", false)]
    public void IsValid_only_accepts_short_safe_ids(string? value, bool expected) =>
        Assert.Equal(expected, CorrelationContext.IsValid(value));

    [Fact]
    public void IsValid_rejects_overlong_ids() =>
        Assert.False(CorrelationContext.IsValid(new string('a', 65)));

    [Fact]
    public void Begin_sets_and_restores_the_ambient_id()
    {
        Assert.Null(CorrelationContext.Current);

        using (CorrelationContext.Begin("outer"))
        {
            Assert.Equal("outer", CorrelationContext.Current);

            using (CorrelationContext.Begin("inner"))
            {
                Assert.Equal("inner", CorrelationContext.Current);
            }

            Assert.Equal("outer", CorrelationContext.Current);
        }

        Assert.Null(CorrelationContext.Current);
    }

    [Fact]
    public async Task Middleware_echoes_a_valid_incoming_id()
    {
        using var host = await StartAsync();
        var client = host.GetTestClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/echo");
        request.Headers.Add(CorrelationContext.HeaderName, "my-trace-1");
        var response = await client.SendAsync(request);

        Assert.Equal("my-trace-1", response.Headers.GetValues(CorrelationContext.HeaderName).Single());
        Assert.Equal("my-trace-1", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Middleware_generates_an_id_when_missing_or_unsafe()
    {
        using var host = await StartAsync();
        var client = host.GetTestClient();

        var missing = await client.GetAsync("/echo");
        var generated = missing.Headers.GetValues(CorrelationContext.HeaderName).Single();
        Assert.True(CorrelationContext.IsValid(generated));
        Assert.Equal(generated, await missing.Content.ReadAsStringAsync());

        using var unsafeRequest = new HttpRequestMessage(HttpMethod.Get, "/echo");
        unsafeRequest.Headers.TryAddWithoutValidation(CorrelationContext.HeaderName, "bad value!");
        var replaced = await client.SendAsync(unsafeRequest);
        Assert.NotEqual("bad value!", replaced.Headers.GetValues(CorrelationContext.HeaderName).Single());
    }

    [Fact]
    public async Task Unhandled_exceptions_become_problem_details_carrying_the_correlation_id()
    {
        using var host = await StartAsync();
        var client = host.GetTestClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/boom");
        request.Headers.Add(CorrelationContext.HeaderName, "failing-call-7");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("failing-call-7", response.Headers.GetValues(CorrelationContext.HeaderName).Single());

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("failing-call-7", body.RootElement.GetProperty("correlationId").GetString());
        Assert.Equal(500, body.RootElement.GetProperty("status").GetInt32());
        // production must not leak the exception message
        Assert.DoesNotContain("secret internals", body.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Downstream_not_found_is_mapped_to_404()
    {
        using var host = await StartAsync();
        var response = await host.GetTestClient().GetAsync("/missing");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Outgoing_http_calls_carry_the_ambient_correlation_id()
    {
        string? seen = null;
        var terminal = new CapturingHandler(request =>
        {
            seen = request.Headers.GetValues(CorrelationContext.HeaderName).Single();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var client = new HttpClient(new CorrelationIdDelegatingHandler { InnerHandler = terminal });

        using (CorrelationContext.Begin("outgoing-9"))
        {
            await client.GetAsync("http://downstream/test");
        }

        Assert.Equal("outgoing-9", seen);
    }

    private static async Task<IHost> StartAsync() =>
        await new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .UseEnvironment("Production")
                .ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddProblemDetails(o => o.CustomizeProblemDetails = ProblemDetailsCorrelation.Enrich);
                    services.AddExceptionHandler<GlobalExceptionHandler>();
                })
                .Configure(app =>
                {
                    app.UseMiddleware<CorrelationIdMiddleware>();
                    app.UseExceptionHandler();
                    app.UseRouting();
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapGet("/echo", () => CorrelationContext.Current);
                        endpoints.MapGet("/boom", (Func<string>)(() => throw new InvalidOperationException("secret internals")));
                        endpoints.MapGet("/missing", (Func<string>)(() => throw new HttpRequestException("nope", null, HttpStatusCode.NotFound)));
                    });
                }))
            .StartAsync();

    private sealed class CapturingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
