using Microsoft.Extensions.DependencyInjection;

namespace CPFHub;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers <see cref="ICPFHubClient"/> as a typed HttpClient.</summary>
    public static IHttpClientBuilder AddCPFHub(this IServiceCollection services, string apiKey) =>
        services.AddCPFHub(o => o.ApiKey = apiKey);

    /// <summary>Registers <see cref="ICPFHubClient"/> as a typed HttpClient with custom options.</summary>
    public static IHttpClientBuilder AddCPFHub(this IServiceCollection services, Action<CPFHubOptions> configure)
    {
        var options = new CPFHubOptions();
        configure(options);
        services.AddSingleton(options);
        return services.AddHttpClient<ICPFHubClient, CPFHubClient>()
            .ConfigurePrimaryHttpMessageHandler(CPFHubClient.CreateHandler)
            // The default loggers write the request URL, which contains the CPF.
            .RemoveAllLoggers();
    }
}
