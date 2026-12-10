using System.Reflection;
using UseCases.OutputPorts.Releases;

namespace GeoClubBot.Services;

/// <summary>
/// The version the build was given (#573): the <c>BotVersion</c> assembly metadata, set from the image's
/// <c>BOT_VERSION</c> build argument.
/// </summary>
public sealed class AssemblyBotBuildInfo(string? version) : IBotBuildInfo
{
    public const string MetadataKey = "BotVersion";

    public string? Version { get; } = string.IsNullOrWhiteSpace(version) ? null : version.Trim();

    public static AssemblyBotBuildInfo FromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var version = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == MetadataKey)
            ?.Value;
        return new AssemblyBotBuildInfo(version);
    }
}
