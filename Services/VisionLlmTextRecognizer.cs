using System.Drawing;

namespace League.Services;

/// <summary>
/// Adapts a vision-capable OpenAI-compatible LLM (via ChatHistoryAiService.RecognizeChatImageAsync) into
/// ITextRecognizer so InGameChatHistoryScanner can use cloud VLM OCR directly on native color screenshots.
/// </summary>
public sealed class VisionLlmTextRecognizer(
    ChatHistoryAiService aiService,
    ChatAiRequestOptions options,
    ChatAiMatchContext? matchContext = null
) : ITextRecognizer
{
    public async Task<IReadOnlyList<RecognizedLine>> RecognizeAsync(Bitmap image, CancellationToken token)
    {
        IReadOnlyList<string> lines = await aiService.RecognizeChatImageAsync(image, options, token, matchContext);
        if (lines.Count == 0)
        {
            return [];
        }

        var result = new List<RecognizedLine>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            // Assign evenly spaced distinct Y coordinates so GroupRecognizedLines preserves exact VLM line order.
            result.Add(new RecognizedLine(lines[i], new Rectangle(0, i * 24, Math.Max(100, image.Width), 20)));
        }

        return result;
    }
}
