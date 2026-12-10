using Configuration;
using GeoClubBot.DependencyInjection.Modules;
using Microsoft.Extensions.DependencyInjection.Extensions;
using UseCases.OutputPorts.GeoGuessr;

namespace GeoClubBot.DependencyInjection;

/// <summary>
/// Composition root entry point. Delegates each bounded slice to its own module.
/// </summary>
public static class ClubBotServices
{
    public static void AddClubBotServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Applies to every resilience pipeline in the app, wherever it is registered.
        services.AddResilienceTelemetryDefaults();

        // Lets tests control the time the caching readers stamp on what they read.
        services.TryAddSingleton(TimeProvider.System);

        services.AddPersistenceModule(configuration);
        services.AddDiscordAdaptersModule();
        services.AddGeoGuessrSocketModule();
        services.AddDiscordActivityModule();
        services.AddGeoGuessrIntegrationModule();
        services.AddRenderingModule();
        services.AddClubMembersModule();
        services.AddReleaseNotesModule();
        services.AddQuartzModule();
        services.AddAiServicesIfConfigured(configuration);
    }

    public static void AddGeoGuessrHttpClients(this IServiceCollection services, IConfiguration configuration)
    {
        var geoGuessrConfig = new GeoGuessrConfiguration
        {
            SyncSchedule = null!,
            ActivityNcfaToken = null!,
            UserProfileNcfaToken = null!,
            Clubs = null!
        };
        configuration.GetSection(GeoGuessrConfiguration.SectionName).Bind(geoGuessrConfig);

        foreach (var club in geoGuessrConfig.Clubs)
        {
            services.AddHttpClient($"GeoGuessr_{club.ClubId}", client =>
                {
                    client.BaseAddress = new Uri("https://www.geoguessr.com/api");
                    client.DefaultRequestHeaders.Add("Cookie", $"_ncfa={club.NcfaToken}");
                })
                .AddResilienceHandler($"GeoGuessrApiResiliencePipeline_{club.ClubId}",
                    ResiliencePipelines.AddGeoGuessrApiResiliencePipeline);
        }

        services.AddHttpClient(GeoGuessrClientFactory.ActivityHttpClientName, client =>
            {
                client.BaseAddress = new Uri("https://www.geoguessr.com/api");
                client.DefaultRequestHeaders.Add("Cookie", $"_ncfa={geoGuessrConfig.ActivityNcfaToken}");
            })
            .AddResilienceHandler("GeoGuessrApiResiliencePipeline_Activity",
                ResiliencePipelines.AddGeoGuessrApiResiliencePipeline);

        services.AddHttpClient(GeoGuessrClientFactory.UserProfileHttpClientName, client =>
            {
                client.BaseAddress = new Uri("https://www.geoguessr.com/api");
                client.DefaultRequestHeaders.Add("Cookie", $"_ncfa={geoGuessrConfig.UserProfileNcfaToken}");
            })
            .AddResilienceHandler("GeoGuessrApiResiliencePipeline_UserProfile",
                ResiliencePipelines.AddGeoGuessrApiResiliencePipeline);

        services.AddSingleton<IGeoGuessrClientFactory, GeoGuessrClientFactory>();
    }
}
