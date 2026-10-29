using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Services;

/// <summary>
/// On-demand augment recognition for the mini wave widget. The widget asks with <c>augment-scan-request.json</c>; one
/// scan runs at a time off the polling thread, and its result is answered in <c>augment-scan-status.json</c>. Nothing
/// is sent to chat from here: the widget sends the previewed augments through the ordinary chat request.
/// </summary>
public sealed class GameBarAugmentScan : IDisposable
{
    public const string RequestFile = "augment-scan-request.json";
    public const string StatusFile = "augment-scan-status.json";
    private const int MaxRequestBytes = 1024;

    private readonly WidgetFiles _files;
    private readonly HashSet<string> _seen = new();
    private readonly object _gate = new();
    private CancellationTokenSource? _running;
    private Task _scan = Task.CompletedTask;
    private string _session = "";
    private bool _enabled,
        _disposed;

    public GameBarAugmentScan(WidgetFiles files) => _files = files;

    /// <summary>The scan in progress, or a completed task; tests and shutdown wait on it.</summary>
    public Task Running
    {
        get
        {
            lock (_gate)
            {
                return _scan;
            }
        }
    }

    /// <param name="session">The game the widget's requests must name; empty outside a game.</param>
    /// <param name="enabled">Whether scanning is offered now; turning it off cancels a scan in progress.</param>
    /// <param name="scan">Reads the screen. It runs on the thread pool and must honour its token.</param>
    public async Task PollAsync(
        string session,
        bool enabled,
        Func<CancellationToken, Task<AugmentScanResult>> scan,
        long now,
        CancellationToken token
    )
    {
        if (_disposed)
        {
            return;
        }

        if (session != _session || enabled != _enabled)
        {
            // A scan for an earlier game or after the row was withdrawn must not answer. Its own writes end before the
            // files are cleared, so a status it was writing does not reappear afterwards.
            Cancel();
            _session = session;
            _enabled = enabled;
            await Running;
            _seen.Clear();
            _files.Delete(StatusFile);
            _files.Delete(RequestFile);
            return;
        }

        if (!enabled || session.Length == 0)
        {
            return;
        }

        var request = await _files.ReadAsync(
            RequestFile,
            MaxRequestBytes,
            value => AugmentScanRequest.Parse(value, session, now)
        );
        if (request == null || !Running.IsCompleted || _seen.Count >= 256 || !_seen.Add(request.Id))
        {
            return;
        }

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        lock (_gate)
        {
            _running = cancellation;
            _scan = RunAsync(request, scan, cancellation);
        }
    }

    private async Task RunAsync(
        AugmentScanRequest request,
        Func<CancellationToken, Task<AugmentScanResult>> scan,
        CancellationTokenSource cancellation
    )
    {
        var token = cancellation.Token;
        try
        {
            await PublishAsync(request, "scanning", null, token).ConfigureAwait(false);
            AugmentScanResult result;
            try
            {
                result = await Task.Run(() => scan(token), token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                AppLog.Shared.Warn(LogCategory.Ui, "海克斯识别失败", e);
                result = AugmentScanResult.Failed("识别失败，请重试。");
            }

            await PublishAsync(request, result.Recognized ? "done" : "failed", result, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancelled by a new game, the row going away or shutdown: the widget drops its request on its own.
        }
        catch (IOException e)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "海克斯识别结果未能写给组件", e);
        }
        catch (UnauthorizedAccessException e)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "海克斯识别结果未能写给组件", e);
        }
        finally
        {
            lock (_gate)
            {
                if (_running == cancellation)
                {
                    _running = null;
                }
            }

            cancellation.Dispose();
        }
    }

    private async Task PublishAsync(
        AugmentScanRequest request,
        string state,
        AugmentScanResult? result,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        var status = new JObject
        {
            ["protocol"] = 1,
            ["id"] = request.Id,
            ["session"] = request.Session,
            ["state"] = state,
            ["complete"] = result != null,
            ["message"] = result?.Message ?? "",
            // offer: the choice on screen, for the own champion; chat: teammates' augments, each with its slot.
            ["kind"] =
                result == null ? ""
                : result.Cards.Count > 0 ? "offer"
                : result.Picks.Count > 0 ? "chat"
                : "",
            ["cards"] = new JArray(
                (result?.Cards ?? []).Select(card => new JObject { ["id"] = card.Id, ["name"] = card.Name })
            ),
            ["picks"] = new JArray(
                (result?.Picks ?? []).Select(pick => new JObject
                {
                    ["slot"] = pick.Champion.Slot,
                    ["championId"] = pick.Champion.ChampionId,
                    ["champion"] = pick.Champion.Name,
                    ["id"] = pick.Augment.Id,
                    ["name"] = pick.Augment.Name,
                })
            ),
            ["updatedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
        await _files.WriteAsync(StatusFile, "augment-scan-" + request.Id + ".tmp", status).ConfigureAwait(false);
    }

    private void Cancel()
    {
        lock (_gate)
        {
            _running?.Cancel();
            _running = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Cancel();
    }
}
