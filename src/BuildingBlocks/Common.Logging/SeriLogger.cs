using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Debugging;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Serilog.Formatting.Elasticsearch;
using Serilog.Sinks.Elasticsearch;

namespace Common.Logging;

/// <summary>
/// Central Serilog configuration shared by every service.
/// Every event is enriched with <c>CorrelationId</c>, <c>Application</c>, <c>Environment</c> and <c>MachineName</c>
/// and is shipped to the console (text or JSON) and, when configured, to Elasticsearch.
/// </summary>
public static class SeriLogger
{
    private const string TextTemplate =
        "[{Timestamp:HH:mm:ss.fff} {Level:u3}] [{CorrelationId}] {SourceContext}: {Message:lj}{NewLine}{Exception}";

    public static Action<HostBuilderContext, LoggerConfiguration> Configure => (context, configuration) =>
    {
        var environment = context.HostingEnvironment;
        var application = environment.ApplicationName ?? "unknown";

        SelfLog.Enable(Console.Error);

        configuration
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            // the exception handler middleware logs a second copy of every exception we already log ourselves
            .MinimumLevel.Override("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", LogEventLevel.Fatal)
            .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.WithMachineName()
            .Enrich.WithProperty("Application", application)
            .Enrich.WithProperty("Environment", environment.EnvironmentName);

        if (context.Configuration.GetValue<bool>("LoggingOptions:JsonConsole"))
        {
            configuration.WriteTo.Console(new RenderedCompactJsonFormatter());
        }
        else
        {
            configuration.WriteTo.Console(outputTemplate: TextTemplate);
        }

        configuration.WriteTo.Debug(outputTemplate: TextTemplate);

        var elasticUri = context.Configuration.GetValue<string>("ElasticConfiguration:Uri");
        if (!string.IsNullOrWhiteSpace(elasticUri) && context.Configuration.GetValue("ElasticConfiguration:Enabled", true))
        {
            var indexName = application.ToLowerInvariant().Replace('.', '-');
            var env = environment.EnvironmentName.ToLowerInvariant().Replace('.', '-');

            var options = new ElasticsearchSinkOptions(new Uri(elasticUri))
            {
                IndexFormat = $"applogs-{indexName}-{env}-{{0:yyyy.MM.dd}}",
                // Index template (single shard, CorrelationId as keyword) is installed once by the
                // elasticsearch-init job of docker-compose / Terraform. The sink's own template registration
                // writes the legacy format, which Elasticsearch 8 rejects.
                AutoRegisterTemplate = false,
                TypeName = null,
                // properties at the top level: CorrelationId, Application, ... (not nested under "fields")
                CustomFormatter = new ElasticsearchJsonFormatter(inlineFields: true, renderMessage: true),
                BatchPostingLimit = 50,
                Period = TimeSpan.FromSeconds(2),
                EmitEventFailure = EmitEventFailureHandling.WriteToSelfLog
            };

            var username = context.Configuration["ElasticConfiguration:Username"];
            var password = context.Configuration["ElasticConfiguration:Password"];
            if (!string.IsNullOrWhiteSpace(username))
            {
                options.ModifyConnectionSettings = settings => settings.BasicAuthentication(username, password);
            }

            configuration.WriteTo.Elasticsearch(options);
        }

        // Last, so appsettings / environment variables (Serilog__MinimumLevel__Default=Debug) can override the defaults above.
        configuration.ReadFrom.Configuration(context.Configuration);
    };
}
