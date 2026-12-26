using League.Models;

namespace League.Services;

public enum OverlayVoicePhase
{
    Idle,
    Preparing,
    Listening,
    Recognizing,
    Ready,
    Error,
}

public sealed record OverlayVoiceSnapshot(OverlayVoicePhase Phase, string Text, string Status)
{
    public bool IsBusy =>
        Phase is OverlayVoicePhase.Preparing or OverlayVoicePhase.Listening or OverlayVoicePhase.Recognizing;

    public bool CanSend => Phase == OverlayVoicePhase.Ready && !string.IsNullOrWhiteSpace(Text);

    public static OverlayVoiceSnapshot Empty { get; } = new(OverlayVoicePhase.Idle, string.Empty, string.Empty);
}

/// <summary>
/// On-demand in-process Chinese voice dictation controller for the floating overlay.
/// Uses the same local SenseVoice engine as champion select and Game Bar, and never sends chat automatically.
/// </summary>
public sealed class InGameOverlayVoiceController : IDisposable
{
    public const int MaxCharacters = 180;

    private readonly object _gate = new();
    private readonly Func<IDesktopVoiceSession> _factory;
    private IDesktopVoiceSession? _session;
    private CancellationTokenSource? _cancellation;
    private OverlayVoiceSnapshot _snapshot = OverlayVoiceSnapshot.Empty;
    private bool _disposed;

    public InGameOverlayVoiceController(Func<IDesktopVoiceSession>? factory = null) =>
        _factory = factory ?? (() => new SenseVoiceSession());

    public event Action<OverlayVoiceSnapshot>? StateChanged;

    public OverlayVoiceSnapshot Current
    {
        get
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }
    }

    public bool StartOrStop()
    {
        IDesktopVoiceSession? activeToStop = null;
        lock (_gate)
        {
            if (_disposed)
            {
                return false;
            }

            if (_session != null)
            {
                if (_snapshot.Phase is OverlayVoicePhase.Preparing or OverlayVoicePhase.Listening)
                {
                    activeToStop = _session;
                    _snapshot = _snapshot with { Phase = OverlayVoicePhase.Recognizing, Status = "正在识别…" };
                }
                else
                {
                    return false;
                }
            }
            else
            {
                var session = _factory();
                var cts = new CancellationTokenSource();
                _session = session;
                _cancellation = cts;
                _snapshot = new OverlayVoiceSnapshot(OverlayVoicePhase.Preparing, string.Empty, "准备麦克风与模型…");
                EmitUnlocked(_snapshot);
                _ = RunSessionAsync(session, cts);
                return true;
            }
        }

        if (activeToStop != null)
        {
            EmitUnlocked(Current);
            activeToStop.Stop();
            return true;
        }

        return false;
    }

    public void Cancel()
    {
        IDesktopVoiceSession? session;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            session = _session;
            cts = _cancellation;
            _session = null;
            _cancellation = null;
            _snapshot = OverlayVoiceSnapshot.Empty;
        }

        if (cts != null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already cleaned up by RunSessionAsync.
            }
        }

        session?.Stop();
        EmitUnlocked(OverlayVoiceSnapshot.Empty);
    }

    public void ClearRecognizedText(string status = "")
    {
        OverlayVoiceSnapshot next;
        lock (_gate)
        {
            if (_session != null)
            {
                return;
            }

            next = new OverlayVoiceSnapshot(OverlayVoicePhase.Idle, string.Empty, status);
            _snapshot = next;
        }

        EmitUnlocked(next);
    }

    public static string SanitizeChatText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string singleLine = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
        while (singleLine.StartsWith('/'))
        {
            singleLine = singleLine[1..].TrimStart();
        }

        return singleLine.Length > MaxCharacters ? singleLine[..MaxCharacters].TrimEnd() : singleLine;
    }

    private async Task RunSessionAsync(IDesktopVoiceSession session, CancellationTokenSource cts)
    {
        var recognized = new List<string>();
        void OnUpdate(VoiceRecognitionUpdate update) => HandleSessionUpdate(session, cts, recognized, update);

        session.Update += OnUpdate;
        try
        {
            var outcome = await session.RunAsync(cts.Token).ConfigureAwait(false);
            CompleteSession(session, cts, recognized, outcome);
        }
        catch (OperationCanceledException)
        {
            ResetSessionOnCancel(session);
        }
        catch (Exception ex)
        {
            FailSession(session, ex);
        }
        finally
        {
            session.Update -= OnUpdate;
            session.Dispose();
            cts.Dispose();
        }
    }

    private void HandleSessionUpdate(
        IDesktopVoiceSession session,
        CancellationTokenSource cts,
        List<string> recognized,
        VoiceRecognitionUpdate update
    )
    {
        OverlayVoiceSnapshot? next = null;
        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(_session, session) || cts.IsCancellationRequested)
            {
                return;
            }

            if (update.Final && !string.IsNullOrWhiteSpace(update.Text))
            {
                recognized.Add(update.Text.Trim());
            }

            string combined = SanitizeChatText(string.Join(" ", recognized));
            next = update.Stage switch
            {
                "preparing" => new OverlayVoiceSnapshot(
                    OverlayVoicePhase.Preparing,
                    combined,
                    string.IsNullOrWhiteSpace(update.Message) ? "准备中…" : update.Message
                ),
                "recognizing" or "stopping" => new OverlayVoiceSnapshot(
                    OverlayVoicePhase.Recognizing,
                    combined,
                    string.IsNullOrWhiteSpace(update.Message) ? "正在识别…" : update.Message
                ),
                _ => new OverlayVoiceSnapshot(
                    OverlayVoicePhase.Listening,
                    combined,
                    string.IsNullOrWhiteSpace(update.Message) ? "请说话，说完点停止" : update.Message
                ),
            };
            _snapshot = next;
        }

        EmitUnlocked(next);
    }

    private void CompleteSession(
        IDesktopVoiceSession session,
        CancellationTokenSource cts,
        List<string> recognized,
        VoiceRecognitionOutcome outcome
    )
    {
        OverlayVoiceSnapshot? finalSnapshot = null;
        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(_session, session))
            {
                return;
            }

            _session = null;
            _cancellation = null;
            if (outcome.Cancelled || cts.IsCancellationRequested)
            {
                finalSnapshot = OverlayVoiceSnapshot.Empty;
            }
            else
            {
                string text = SanitizeChatText(string.Join(" ", recognized));
                finalSnapshot = string.IsNullOrEmpty(text)
                    ? new OverlayVoiceSnapshot(
                        OverlayVoicePhase.Error,
                        string.Empty,
                        string.IsNullOrWhiteSpace(outcome.Message) ? "未识别到有效语音，请重试。" : outcome.Message
                    )
                    : new OverlayVoiceSnapshot(OverlayVoicePhase.Ready, text, "识别完成，点击「发语音」发送到聊天");
            }

            _snapshot = finalSnapshot;
        }

        EmitUnlocked(finalSnapshot);
    }

    private void ResetSessionOnCancel(IDesktopVoiceSession session)
    {
        OverlayVoiceSnapshot? cancelled = null;
        lock (_gate)
        {
            if (ReferenceEquals(_session, session))
            {
                _session = null;
                _cancellation = null;
                _snapshot = OverlayVoiceSnapshot.Empty;
                cancelled = _snapshot;
            }
        }

        if (cancelled != null)
        {
            EmitUnlocked(cancelled);
        }
    }

    private void FailSession(IDesktopVoiceSession session, Exception ex)
    {
        AppLog.Shared.Warn(LogCategory.Ui, "局内浮窗语音识别失败", ex);
        OverlayVoiceSnapshot? error = null;
        lock (_gate)
        {
            if (!_disposed && ReferenceEquals(_session, session))
            {
                _session = null;
                _cancellation = null;
                string message = string.IsNullOrWhiteSpace(ex.Message)
                    ? "语音识别失败，请检查麦克风或模型。"
                    : ex.Message;
                error = new OverlayVoiceSnapshot(OverlayVoicePhase.Error, string.Empty, message);
                _snapshot = error;
            }
        }

        if (error != null)
        {
            EmitUnlocked(error);
        }
    }

    private void EmitUnlocked(OverlayVoiceSnapshot snapshot) => StateChanged?.Invoke(snapshot);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Cancel();
    }
}
