namespace League.Services;

/// <summary>A line of text and where it is in the image it was read from.</summary>
public sealed record RecognizedLine(string Text, Rectangle Bounds);

/// <summary>Reads lines of text from an image.</summary>
public interface ITextRecognizer
{
    /// <summary>The image is only read, and not kept once the task completes.</summary>
    Task<IReadOnlyList<RecognizedLine>> RecognizeAsync(Bitmap image, CancellationToken token);
}
