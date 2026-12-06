using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Session.OptionsConfiguration;

public sealed class PaymentOptions
{
    public const string SectionName = "Payment";

    [Required, Url]
    public string Url { get; set; } = "";

    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 10;

    public string? ApiKey { get; set; }
}

public sealed class FeatureOptions
{
    public bool NewCheckout { get; set; }

    public int MaxItems { get; set; } = 10;
}

public sealed class EndpointOptions
{
    public string BaseUrl { get; set; } = "";
}

/// <summary>Cross-field rule that attributes cannot express.</summary>
public sealed class PaymentOptionsValidator : IValidateOptions<PaymentOptions>
{
    public ValidateOptionsResult Validate(string? name, PaymentOptions options) =>
        options.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(options.ApiKey)
            ? ValidateOptionsResult.Fail("Payment:Url must use https when an ApiKey is configured (the key would travel in clear text).")
            : ValidateOptionsResult.Success;
}

// ---- consumers of the three options interfaces --------------------------------------------------------------------

/// <summary>IOptions&lt;T&gt;: read ONCE, never changes (even if the file/provider changes).</summary>
public sealed class UsesOptions(IOptions<FeatureOptions> options)
{
    public string Describe() => $"IOptions          -> NewCheckout={options.Value.NewCheckout}, MaxItems={options.Value.MaxItems}";
}

/// <summary>IOptionsSnapshot&lt;T&gt;: re-read at the start of every scope (= every HTTP request). Scoped only.</summary>
public sealed class UsesSnapshot(IOptionsSnapshot<FeatureOptions> options)
{
    public string Describe() => $"IOptionsSnapshot  -> NewCheckout={options.Value.NewCheckout}, MaxItems={options.Value.MaxItems}";
}

/// <summary>IOptionsMonitor&lt;T&gt;: always the CURRENT value, usable from singletons, with change notifications.</summary>
public sealed class UsesMonitor(IOptionsMonitor<FeatureOptions> options)
{
    public string Describe() => $"IOptionsMonitor   -> NewCheckout={options.CurrentValue.NewCheckout}, MaxItems={options.CurrentValue.MaxItems}";
}

// ---- a configuration provider we can poke from the demo (stands in for a file with reloadOnChange / Azure App Configuration) ----

public sealed class ReloadableSource : IConfigurationSource
{
    public ReloadableProvider Provider { get; } = new();

    public IConfigurationProvider Build(IConfigurationBuilder builder) => Provider;
}

public sealed class ReloadableProvider : ConfigurationProvider
{
    public void Update(string key, string value)
    {
        Data[key] = value;
        OnReload();                  // <-- tells the configuration system (and therefore IOptionsMonitor/Snapshot) that values changed
    }
}
