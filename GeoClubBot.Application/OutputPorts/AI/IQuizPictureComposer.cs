namespace UseCases.OutputPorts.AI;

/// <summary>Composes a "which one is from X" question's four pictures into one (#580).</summary>
public interface IQuizPictureComposer
{
    /// <summary>
    /// The four pictures as one JPEG, 2×2 and lettered A–D: A top left, B top right, C bottom left, D bottom
    /// right. Null when a picture cannot be read.
    /// </summary>
    byte[]? Compose(IReadOnlyList<byte[]> pictures);
}
