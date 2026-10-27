using System.Threading.Channels;
using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Services;

public sealed partial class GameBarBridge
{
    private readonly Channel<JObject> _chatPending = Channel.CreateBounded<JObject>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true }
    );

    public async Task<OverlayChatRequest?> ReadChatRequestAsync()
    {
        var scope = _detailScope;
        if (_disposed || scope.Session.Length == 0)
        {
            return null;
        }

        return await _files.ReadAsync(
            "chat-request.json",
            4096,
            value =>
            {
                var current = _detailScope;
                if (current.Session != scope.Session || !current.Heroes.SequenceEqual(scope.Heroes))
                {
                    return null;
                }

                return OverlayChatRequest.Parse(
                    value,
                    current.Session,
                    current.Heroes,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                );
            }
        );
    }

    public void PublishChatStatus(OverlayChatRequest request, string state, string message, bool complete)
    {
        if (_disposed || request.Session != _detailScope.Session)
        {
            return;
        }

        _chatPending.Writer.TryWrite(
            new JObject
            {
                ["protocol"] = 1,
                ["requestId"] = request.Id,
                ["session"] = request.Session,
                ["state"] = state,
                ["message"] = message,
                ["complete"] = complete,
                ["updatedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            }
        );
    }

    private async Task WriteChatLoop()
    {
        await foreach (var data in _chatPending.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (WidgetDirectory.Length == 0 || (string?)data["session"] != _detailScope.Session)
            {
                continue;
            }

            try
            {
                await _files.WriteAsync("chat-status.json", "chat-" + _instance + ".tmp", data).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The widget may close during a write; a later status replaces this optional response.
            }
        }
    }
}
