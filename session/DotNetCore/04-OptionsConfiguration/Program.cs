using Session.OptionsConfiguration;
using Session.Shared;

return await Demo.RunAsync(".NET configuration and the Options pattern", args,
    new Scenario("layering", "Configuration providers: who wins?", Scenarios.Layering),
    new Scenario("reload", "IOptions vs IOptionsSnapshot vs IOptionsMonitor", Scenarios.ReloadAndLifetimes),
    new Scenario("validation", "Validate options and fail fast at startup", Scenarios.ValidationAtStartup),
    new Scenario("named", "Named options and PostConfigure", Scenarios.NamedAndPostConfigure));
