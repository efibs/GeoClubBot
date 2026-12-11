using GeoClubBot.Services;
using Infrastructure.OutputAdapters.Releases;
using UseCases.OutputPorts.Releases;
using UseCases.UseCases.ReleaseNotes;

namespace GeoClubBot.DependencyInjection.Modules;

/// <summary>
/// Release notes for members (#573). Registered whether or not the feature is on: MediatR's scan registers
/// every handler, so their dependencies must always resolve. The Discord adapters are in
/// <see cref="DiscordAdaptersModule"/>, the AI writer's chat client in <c>AiServices</c>.
/// </summary>
public static class ReleaseNotesModule
{
    public static IServiceCollection AddReleaseNotesModule(this IServiceCollection services)
    {
        services.AddSingleton<IBotBuildInfo>(AssemblyBotBuildInfo.FromAssembly(typeof(Program).Assembly));

        services.AddHttpClient(GitHubReleaseHistoryReader.HttpClientName, client =>
        {
            client.BaseAddress = new Uri("https://api.github.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd("GeoClubBot/1.0 (+https://github.com/efibs/geo-club-bot)");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddSingleton<IReleaseHistoryReader, GitHubReleaseHistoryReader>();

        services.AddScoped<ReleaseNotesAccess>();
        services.AddScoped<ReleaseNotesWriter>();
        services.AddScoped<ReleaseNotesDrafting>();

        return services;
    }
}
