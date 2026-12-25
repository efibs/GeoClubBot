namespace UseCases.OutputPorts.AI;

/// <summary>
/// Tells from a guide picture's pixels alone whether a map is set over the photo's edge (#625). PlonkIt
/// marks its regional clues so: a photo with a small map of the country sticking out past its side, the
/// rest of that side transparent. No model is asked, so it holds while the vision models are down.
/// </summary>
public interface IInsetMapDetector
{
    /// <summary>
    /// Whether the picture is a photo with something set over its edge. False when it cannot be read; a map
    /// lying wholly inside the photo leaves no trace here and is the vision model's to see.
    /// </summary>
    Task<bool> HasInsetMapAsync(string imageUrl, CancellationToken cancellationToken = default);
}
