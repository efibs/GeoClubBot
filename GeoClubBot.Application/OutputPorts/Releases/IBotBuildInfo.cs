namespace UseCases.OutputPorts.Releases;

/// <summary>What the running build knows about itself.</summary>
public interface IBotBuildInfo
{
    /// <summary>
    /// The version the image was built as (<c>BOT_VERSION</c>: the release tag, e.g. <c>0.27.0</c>, or
    /// <c>dev-1a2b3c4</c> for a dev image); null for a build that was given none, such as a local run.
    /// </summary>
    string? Version { get; }
}
