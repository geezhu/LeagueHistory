using System.Threading.Channels;
using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Services;

public sealed partial class GameBarBridge
{
    private sealed record DetailScope(string Session, int[] Heroes);

    private volatile DetailScope _detailScope = new("", []);
    private readonly Channel<JObject> _detailPending = Channel.CreateBounded<JObject>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true }
    );

    public async Task<OverlayDetailRequest?> ReadDetailRequestAsync()
    {
        var scope = _detailScope;
        if (_disposed || scope.Session.Length == 0)
        {
            return null;
        }

        return await _files.ReadAsync(
            "detail-request.json",
            4096,
            value =>
                scope != _detailScope
                    ? null
                    : OverlayDetailRequest.Parse(
                        value,
                        scope.Session,
                        scope.Heroes,
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    )
        );
    }

    public void PublishDetail(OverlayDetailRequest request, JObject content)
    {
        var scope = _detailScope;
        if (
            _disposed
            || request.Session != scope.Session
            || request.Slot < 0
            || request.Slot >= scope.Heroes.Length
            || scope.Heroes[request.Slot] != request.ChampionId
        )
        {
            return;
        }

        var data = (JObject)content.DeepClone();
        data["protocol"] = 1;
        data["requestId"] = request.Id;
        data["session"] = request.Session;
        data["championId"] = request.ChampionId;
        data["revision"] = Guid.NewGuid().ToString("N");
        data["updatedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _detailPending.Writer.TryWrite(data);
    }

    private async Task WriteDetailLoop()
    {
        await foreach (var data in _detailPending.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (WidgetDirectory.Length == 0 || (string?)data["session"] != _detailScope.Session)
            {
                continue;
            }

            try
            {
                await _files.WriteAsync("detail.json", "detail-" + _instance + ".tmp", data).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The widget may close during a write; the next selected detail can retry publication.
            }
        }
    }
}
