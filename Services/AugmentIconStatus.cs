namespace League.Services;

public enum AugmentIconState
{
    /// <summary>Not asked for yet: the client has not connected.</summary>
    Waiting,

    /// <summary>Icons not yet on disk are being downloaded; a page meanwhile downloads the ones it shows.</summary>
    Downloading,

    /// <summary>Every icon that could be fetched is on disk; some may have failed and wait for a retry.</summary>
    Ready,

    /// <summary>The download could not start, for one because the catalog is empty.</summary>
    Failed,
}

/// <summary>
/// How far the augment icons on disk are, for the settings row. One per process, since the resources behind it are;
/// <see cref="Changed"/> is raised on whichever thread the download is on, so a page marshals it to its own.
/// </summary>
public sealed class AugmentIconStatus
{
    public static AugmentIconStatus Shared { get; } = new();

    private readonly object _gate = new();

    public AugmentIconState State { get; private set; }

    public string? Patch { get; private set; }

    public int Done { get; private set; }

    /// <summary>While downloading, the icons still to fetch; once ready, the augments in the catalog.</summary>
    public int Total { get; private set; }

    public int FailedCount { get; private set; }

    public event Action? Changed;

    public void Downloading(string? patch, int done, int total)
    {
        lock (_gate)
        {
            State = AugmentIconState.Downloading;
            Patch = patch;
            Done = done;
            Total = total;
        }
        Changed?.Invoke();
    }

    public void Ready(string? patch, int total, int failed)
    {
        lock (_gate)
        {
            State = AugmentIconState.Ready;
            Patch = patch;
            Done = total;
            Total = total;
            FailedCount = failed;
        }
        Changed?.Invoke();
    }

    public void Failed(string? patch)
    {
        lock (_gate)
        {
            State = AugmentIconState.Failed;
            Patch = patch ?? Patch;
        }
        Changed?.Invoke();
    }

    /// <summary>One line for the settings row.</summary>
    public string Describe()
    {
        lock (_gate)
        {
            string version = Patch == null ? "" : $"{Patch} 版 · ";
            return State switch
            {
                AugmentIconState.Downloading => $"正在下载海克斯图标（{Done}/{Total}），完成前按需下载",
                AugmentIconState.Ready when FailedCount > 0 =>
                    $"{version}{Total} 个 · {FailedCount} 个图标下载失败，可重新下载",
                AugmentIconState.Ready => $"{version}{Total} 个 · 已就绪",
                AugmentIconState.Failed => "海克斯图标下载失败，显示时按需下载",
                _ => "连接客户端后加载",
            };
        }
    }
}
