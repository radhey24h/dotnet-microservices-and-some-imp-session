using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Session.Shared;

namespace Session.OptionsConfiguration;

public static class Scenarios
{
    // =========================================================================================== 1
    public static Task Layering()
    {
        Environment.SetEnvironmentVariable("DEMO_Payment__Url", "https://payments.from-env.example");     // '__' = ':' in env var names
        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>                       // 1 (lowest)  ~ appsettings.json
                {
                    ["Payment:Url"] = "https://payments.default.example",
                    ["Payment:TimeoutSeconds"] = "30",
                    ["Payment:ApiKey"] = "dev-key",
                })
                .AddInMemoryCollection(new Dictionary<string, string?>                       // 2           ~ appsettings.Production.json / secret store
                {
                    ["Payment:ApiKey"] = "prod-key-from-secret-store",
                })
                .AddEnvironmentVariables("DEMO_")                                            // 3           ~ container / Kubernetes env
                .AddCommandLine(["--Payment:TimeoutSeconds=5"])                              // 4 (highest) ~ dotnet run -- --Payment:TimeoutSeconds=5
                .Build();

            Demo.Step("Where did each value come from? (IConfigurationRoot.GetDebugView)");
            foreach (var line in config.GetDebugView().Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                Demo.Info("  " + line.TrimEnd());
            }

            Demo.Step("Bound to a strongly typed class");
            var options = config.GetSection(PaymentOptions.SectionName).Get<PaymentOptions>()!;
            Demo.Info($"  Url={options.Url}  TimeoutSeconds={options.TimeoutSeconds}  ApiKey={options.ApiKey}");
        }
        finally
        {
            Environment.SetEnvironmentVariable("DEMO_Payment__Url", null);
        }

        Demo.Lesson("Later providers override earlier ones, key by key. Typical order: appsettings.json < appsettings.{Environment}.json < user-secrets (Development) < environment variables < command line. Never log the debug view in production: it contains secrets.");
        return Task.CompletedTask;
    }

    // =========================================================================================== 2
    public static async Task ReloadAndLifetimes()
    {
        var source = new ReloadableSource();
        source.Provider.Update("Feature:NewCheckout", "false");
        source.Provider.Update("Feature:MaxItems", "10");
        var config = new ConfigurationBuilder().Add(source).Build();

        var services = new ServiceCollection();
        services.AddOptions<FeatureOptions>().Bind(config.GetSection("Feature"));
        services.AddSingleton<UsesOptions>();                 // IOptions in a singleton
        services.AddSingleton<UsesMonitor>();                 // IOptionsMonitor in a singleton
        services.AddScoped<UsesSnapshot>();                   // IOptionsSnapshot must be scoped

        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var singletonOptions = provider.GetRequiredService<UsesOptions>();
        var singletonMonitor = provider.GetRequiredService<UsesMonitor>();

        var monitor = provider.GetRequiredService<IOptionsMonitor<FeatureOptions>>();
        using var subscription = monitor.OnChange(o => Demo.Good($"  >>> OnChange callback: NewCheckout is now {o.NewCheckout}, MaxItems={o.MaxItems}"));

        // A request that is already running while the configuration changes:
        using var longRequest = provider.CreateScope();
        var longRequestSnapshot = longRequest.ServiceProvider.GetRequiredService<UsesSnapshot>();
        _ = longRequestSnapshot.Describe();                   // first access caches the value for this scope (snapshots are lazy!)

        void PrintAll(string title, IServiceScope scope)
        {
            Demo.Step(title);
            Demo.Info("  " + singletonOptions.Describe());
            Demo.Info("  " + singletonMonitor.Describe());
            Demo.Info("  " + scope.ServiceProvider.GetRequiredService<UsesSnapshot>().Describe() + "   (this scope)");
        }

        using (var scope = provider.CreateScope()) PrintAll("Before the change", scope);

        Demo.Warn("  *** configuration changes: NewCheckout=true, MaxItems=50 ***");
        source.Provider.Update("Feature:NewCheckout", "true");
        source.Provider.Update("Feature:MaxItems", "50");

        using (var scope = provider.CreateScope()) PrintAll("After the change, in a NEW request", scope);

        Demo.Step("The request that was already running when the change happened");
        Demo.Info("  " + longRequestSnapshot.Describe() + "   (its snapshot is frozen for its whole lifetime: consistent within a request)");

        Demo.Warn("  note: OnChange fired TWICE (once per key) and the first callback saw a half-updated state (NewCheckout=true, MaxItems=10).");
        Demo.Lesson("IOptions: fixed at first use. IOptionsSnapshot: refreshed per request, consistent inside one request. IOptionsMonitor: live value + OnChange, the only choice for singletons/BackgroundServices that must react to changes.");
    }

    // =========================================================================================== 3
    public static async Task ValidationAtStartup()
    {
        foreach (var validateOnStart in new[] { false, true })
        {
            Demo.Step(validateOnStart
                ? "WITH ValidateOnStart: the host refuses to start with bad configuration"
                : "WITHOUT ValidateOnStart: the host starts happily, the bug explodes at first use (maybe at 3 a.m.)");

            var builder = Host.CreateApplicationBuilder();
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Payment:Url"] = "not-a-url",
                ["Payment:TimeoutSeconds"] = "500",
            });

            var optionsBuilder = builder.Services.AddOptions<PaymentOptions>()
                .BindConfiguration(PaymentOptions.SectionName)
                .ValidateDataAnnotations();                                              // [Required], [Url], [Range]
            builder.Services.AddSingleton<IValidateOptions<PaymentOptions>, PaymentOptionsValidator>();
            if (validateOnStart)
            {
                optionsBuilder.ValidateOnStart();
            }

            using var host = builder.Build();
            try
            {
                await host.StartAsync();
                Demo.Info("  host started.");
                _ = host.Services.GetRequiredService<IOptions<PaymentOptions>>().Value;   // <-- first use
            }
            catch (OptionsValidationException ex)
            {
                Demo.Bad($"  {(validateOnStart ? "host failed to START" : "failed at FIRST USE")}: {ex.Failures.Count()} problem(s)");
                foreach (var failure in ex.Failures)
                {
                    Demo.Info($"    - {failure}");
                }
            }
        }

        Demo.Step("Cross-field rule from IValidateOptions<T> (https required when an ApiKey exists)");
        var cross = new PaymentOptionsValidator().Validate(null, new PaymentOptions { Url = "http://insecure.example", ApiKey = "secret" });
        Demo.Info($"  {string.Join(" ", cross.Failures ?? [])}");

        Demo.Lesson("Fail fast: validate options with data annotations / IValidateOptions and call ValidateOnStart(). A wrong configuration should stop the deployment (readiness never turns green), not break a request later.");
    }

    // =========================================================================================== 4
    public static Task NamedAndPostConfigure()
    {
        var services = new ServiceCollection();
        services.Configure<EndpointOptions>("catalog", o => o.BaseUrl = "https://catalog.internal/ ");
        services.Configure<EndpointOptions>("basket", o => o.BaseUrl = "https://basket.internal");
        services.PostConfigureAll<EndpointOptions>(o => o.BaseUrl = o.BaseUrl.Trim().TrimEnd('/'));   // runs AFTER all Configure calls

        using var provider = services.BuildServiceProvider();
        var monitor = provider.GetRequiredService<IOptionsMonitor<EndpointOptions>>();

        Demo.Info($"  Get(\"catalog\") -> '{monitor.Get("catalog").BaseUrl}'   (raw value had a trailing space and slash)");
        Demo.Info($"  Get(\"basket\")  -> '{monitor.Get("basket").BaseUrl}'");
        Demo.Info($"  Get(\"other\")   -> '{monitor.Get("other").BaseUrl}'   (unknown name = defaults)");

        Demo.Lesson("Named options give you several instances of the same options type (one per downstream service). PostConfigure runs after every Configure, perfect for normalisation and defaults that depend on other settings.");
        return Task.CompletedTask;
    }
}
