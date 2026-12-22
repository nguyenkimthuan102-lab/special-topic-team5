using BrainMemo.BuildingBlocks.Abstractions.Ai;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace BrainMemo.BuildingBlocks.Infrastructure.Ai;

/// <summary>
/// Registers the typed <see cref="IPhoBertClient"/> HTTP client, options binding, and startup validation.
/// </summary>
public static class PhoBertServiceCollectionExtensions
{
    public static IServiceCollection AddPhoBertClient(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment? environment = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        IConfigurationSection section = configuration.GetSection(PhoBertOptions.SectionName);
        bool explicitRequireApiKey = section[nameof(PhoBertOptions.RequireApiKey)] is not null;
        bool requireKeyByEnvironment = environment is not null
            && !environment.IsDevelopment()
            && !environment.IsEnvironment("Testing");

        services.AddOptions<PhoBertOptions>()
            .Bind(section)
            .PostConfigure(options =>
            {
                if (!explicitRequireApiKey && requireKeyByEnvironment)
                {
                    options.RequireApiKey = true;
                }
            })
            .ValidateOnStart();

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<PhoBertOptions>, PhoBertOptionsValidator>());
        services.TryAddSingleton<IPhoBertRetryDelay, SystemPhoBertRetryDelay>();

        services.AddHttpClient<IPhoBertClient, PhoBertHttpClient>((serviceProvider, httpClient) =>
        {
            PhoBertOptions options = serviceProvider.GetRequiredService<IOptions<PhoBertOptions>>().Value;
            httpClient.BaseAddress = options.GetNormalizedBaseUri();
            // Per-attempt timeout is enforced deterministically via CancellationTokenSource in PhoBertHttpClient.
            httpClient.Timeout = Timeout.InfiniteTimeSpan;
        });

        return services;
    }
}
