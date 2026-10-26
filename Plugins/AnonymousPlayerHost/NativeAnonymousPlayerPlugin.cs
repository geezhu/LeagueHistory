using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Plugins;

/// <summary>
/// The anonymous player plugin, a native library with C entry points (docs/anonymous-player-plugin.md). Each call
/// starts a request, the plugin answers through the completion callback, and while it works it reads app data through
/// callbacks tied to the request, so canceling a request also cancels what the plugin is waiting for.
/// </summary>
public sealed class NativeAnonymousPlayerPlugin
{
    public const int ApiVersion = 1;

    private const int HostApiSize = 40;
    private const int StatusCanceled = 1;
    private const int StatusOk = 0;

    private sealed class Request(IAnonymousPlayerHost host, CancellationTokenSource source)
    {
        public IAnonymousPlayerHost Host { get; } = host;

        public CancellationTokenSource Source { get; } = source;

        public TaskCompletionSource<string?> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int VersionFunction();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void InitializeFunction(IntPtr host, IntPtr complete);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void BeginFunction(long requestId, IntPtr request);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void CancelFunction(long requestId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void CompleteFunction(long requestId, int status, IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int IsCurrentFunction(long requestId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetMatchesFunction(long requestId, IntPtr puuid, IntPtr queueFilter, int count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetByPuuidFunction(long requestId, IntPtr puuid);

    private readonly ConcurrentDictionary<long, Request> _requests = new();
    private readonly BeginFunction _getMatches;
    private readonly BeginFunction _nameRoster;
    private readonly BeginFunction _getMastery;
    private readonly CancelFunction _cancel;

    // The native side keeps these function pointers, so the delegates must live as long as the process.
    private readonly CompleteFunction _completeCallback;
    private readonly IsCurrentFunction _isCurrentCallback;
    private readonly GetMatchesFunction _getMatchesCallback;
    private readonly GetByPuuidFunction _getSummonerCallback;
    private readonly GetByPuuidFunction _getMasteryCallback;
    private long _nextRequest;

    private NativeAnonymousPlayerPlugin(IntPtr library)
    {
        if (Export<VersionFunction>(library, "AnonymousPlayer_ApiVersion")() != ApiVersion)
        {
            throw new InvalidOperationException("The plugin was built for another interface version.");
        }

        _getMatches = Export<BeginFunction>(library, "AnonymousPlayer_GetMatches");
        _nameRoster = Export<BeginFunction>(library, "AnonymousPlayer_NameRoster");
        _getMastery = Export<BeginFunction>(library, "AnonymousPlayer_GetMastery");
        _cancel = Export<CancelFunction>(library, "AnonymousPlayer_Cancel");
        _completeCallback = Complete;
        _isCurrentCallback = HostIsCurrent;
        _getMatchesCallback = HostGetMatches;
        _getSummonerCallback = (id, puuid) =>
            ReadByPuuid(id, puuid, (host, text, token) => host.GetSummonerAsync(text, token));
        _getMasteryCallback = (id, puuid) =>
            ReadByPuuid(id, puuid, (host, text, token) => host.GetMasteryAsync(text, token));

        // Layout of the plugin's host table: the size, then four function pointers at 8-byte steps.
        IntPtr table = Marshal.AllocHGlobal(HostApiSize);
        Marshal.WriteInt32(table, 0, HostApiSize);
        Marshal.WriteIntPtr(table, 8, Marshal.GetFunctionPointerForDelegate(_isCurrentCallback));
        Marshal.WriteIntPtr(table, 16, Marshal.GetFunctionPointerForDelegate(_getMatchesCallback));
        Marshal.WriteIntPtr(table, 24, Marshal.GetFunctionPointerForDelegate(_getSummonerCallback));
        Marshal.WriteIntPtr(table, 32, Marshal.GetFunctionPointerForDelegate(_getMasteryCallback));
        Export<InitializeFunction>(library, "AnonymousPlayer_Initialize")(
            table,
            Marshal.GetFunctionPointerForDelegate(_completeCallback)
        );
    }

    /// <summary>Loads the plugin library; throws when it is not a plugin this app can use.</summary>
    public static NativeAnonymousPlayerPlugin Load(string path) => new(NativeLibrary.Load(path));

    /// <summary>The match list for a player entry of the client's data, or null when the plugin does not handle it.</summary>
    public async Task<AnonymousMatches?> GetMatchesAsync(
        IAnonymousPlayerHost host,
        JToken player,
        string queueFilter,
        int count,
        CancellationToken cancellationToken
    )
    {
        var request = new JObject
        {
            ["scope"] = host.Scope,
            ["player"] = player.DeepClone(),
            ["queueFilter"] = queueFilter,
            ["count"] = count,
        };
        string? json = await RunAsync(host, _getMatches, request, cancellationToken).ConfigureAwait(false);
        if (json == null)
        {
            return null;
        }

        var reply = JObject.Parse(json);
        return new((string?)reply["puuid"] ?? "", reply["matches"]?.ToString(Newtonsoft.Json.Formatting.None) ?? "[]");
    }

    public async Task<IReadOnlyList<AnonymousName>> NameRosterAsync(
        IAnonymousPlayerHost host,
        AnonymousRoster roster,
        CancellationToken cancellationToken
    )
    {
        var request = new JObject
        {
            ["scope"] = host.Scope,
            ["matchId"] = roster.MatchId,
            ["session"] = roster.Session.DeepClone(),
            ["known"] = new JArray(roster.KnownPuuids),
            ["slots"] = new JArray(
                roster.Slots.Select(slot => new JObject { ["championId"] = slot.ChampionId, ["hidden"] = slot.Hidden })
            ),
        };
        string? json = await RunAsync(host, _nameRoster, request, cancellationToken).ConfigureAwait(false);
        return json == null
            ? []
            : JArray
                .Parse(json)
                .OfType<JObject>()
                .Select(item => new AnonymousName((int?)item["index"] ?? -1, (string?)item["name"] ?? ""))
                .ToArray();
    }

    /// <summary>Mastery JSON array of the hidden player using <paramref name="championId"/> in a match, or null.</summary>
    public Task<string?> GetMasteryAsync(
        IAnonymousPlayerHost host,
        string matchId,
        int championId,
        CancellationToken cancellationToken
    ) =>
        RunAsync(
            host,
            _getMastery,
            new JObject
            {
                ["scope"] = host.Scope,
                ["matchId"] = matchId,
                ["championId"] = championId,
            },
            cancellationToken
        );

    private static T Export<T>(IntPtr library, string name)
        where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));

    private async Task<string?> RunAsync(
        IAnonymousPlayerHost host,
        BeginFunction begin,
        JObject requestJson,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        long id = Interlocked.Increment(ref _nextRequest);
        var request = new Request(host, CancellationTokenSource.CreateLinkedTokenSource(cancellationToken));
        _requests[id] = request;
        await using var cancellation = cancellationToken.Register(() => Cancel(id, request));
        IntPtr text = Marshal.StringToCoTaskMemUTF8(requestJson.ToString(Newtonsoft.Json.Formatting.None));
        try
        {
            begin(id, text);
        }
        catch
        {
            if (_requests.TryRemove(id, out _))
            {
                request.Source.Dispose();
            }

            throw;
        }
        finally
        {
            // The plugin copies the request before begin returns.
            Marshal.FreeCoTaskMem(text);
        }

        return await request.Done.Task.ConfigureAwait(false);
    }

    private void Cancel(long id, Request request)
    {
        try
        {
            request.Source.Cancel();
            _cancel(id);
        }
        catch (ObjectDisposedException)
        {
            // The request finished while the cancel was on its way; there is nothing left to cancel.
        }
    }

    // Called by the plugin on one of its own threads, so it only hands the outcome to the waiting task.
    private void Complete(long requestId, int status, IntPtr result)
    {
        string? text = TakeString(result);
        if (!_requests.TryRemove(requestId, out var request))
        {
            return;
        }

        var token = request.Source.Token;
        request.Source.Dispose();
        switch (status)
        {
            case StatusOk:
                request.Done.TrySetResult(text);
                break;
            case StatusCanceled:
                request.Done.TrySetCanceled(token);
                break;
            default:
                request.Done.TrySetException(new HttpRequestException(text ?? "匿名玩家插件失败。"));
                break;
        }
    }

    private int HostIsCurrent(long requestId) =>
        _requests.TryGetValue(requestId, out var request) && request.Host.IsCurrent ? 1 : 0;

    private IntPtr HostGetMatches(long requestId, IntPtr puuid, IntPtr queueFilter, int count)
    {
        string puuidText = Marshal.PtrToStringUTF8(puuid) ?? "";
        string queueText = Marshal.PtrToStringUTF8(queueFilter) ?? "";
        return Read(requestId, (host, token) => host.GetMatchesAsync(puuidText, queueText, count, token));
    }

    private IntPtr ReadByPuuid(
        long requestId,
        IntPtr puuid,
        Func<IAnonymousPlayerHost, string, CancellationToken, Task<string?>> read
    )
    {
        string text = Marshal.PtrToStringUTF8(puuid) ?? "";
        return Read(requestId, (host, token) => read(host, text, token));
    }

    // The plugin calls from a pool thread of its own, so waiting here blocks neither the UI nor the plugin's callers.
    private IntPtr Read(long requestId, Func<IAnonymousPlayerHost, CancellationToken, Task<string?>> read)
    {
        try
        {
            if (!_requests.TryGetValue(requestId, out var request))
            {
                return IntPtr.Zero;
            }

            string? json = read(request.Host, request.Source.Token).GetAwaiter().GetResult();
            return json == null ? IntPtr.Zero : Marshal.StringToCoTaskMemUTF8(json);
        }
        catch (Exception error)
        {
            // An exception cannot cross into native code; the plugin sees the data as unavailable.
            if (error is not (OperationCanceledException or ObjectDisposedException))
            {
                AppLog.Shared.Warn(LogCategory.Data, "[匿名玩家插件] 读取数据失败。", error);
            }

            return IntPtr.Zero;
        }
    }

    private static string? TakeString(IntPtr text)
    {
        if (text == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUTF8(text);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }
}
