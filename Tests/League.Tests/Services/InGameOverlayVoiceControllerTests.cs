using League.Services;
using Xunit;

namespace League.Tests.Services;

public sealed class InGameOverlayVoiceControllerTests
{
    private sealed class FakeVoiceSession : IDesktopVoiceSession
    {
        private readonly TaskCompletionSource<VoiceRecognitionOutcome> _done = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        public event Action<VoiceRecognitionUpdate>? Update;

        public bool Stopped { get; private set; }

        public bool Disposed { get; private set; }

        public Task<VoiceRecognitionOutcome> RunAsync(CancellationToken token)
        {
            token.Register(() => _done.TrySetCanceled(token));
            return _done.Task;
        }

        public void Emit(VoiceRecognitionUpdate update) => Update?.Invoke(update);

        public void Complete(VoiceRecognitionOutcome outcome) => _done.TrySetResult(outcome);

        public void Stop() => Stopped = true;

        public void Dispose() => Disposed = true;
    }

    [Fact]
    public async Task StartOrStop_RecognizesText_TransitionsToReadyWithoutAutoSending()
    {
        var fake = new FakeVoiceSession();
        var states = new List<OverlayVoiceSnapshot>();
        var ready = new TaskCompletionSource<OverlayVoiceSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var controller = new InGameOverlayVoiceController(() => fake);
        controller.StateChanged += s =>
        {
            states.Add(s);
            if (s.Phase == OverlayVoicePhase.Ready)
            {
                ready.TrySetResult(s);
            }
        };

        bool started = controller.StartOrStop();
        fake.Emit(new VoiceRecognitionUpdate("", false, 1, "recording", "可以说话了"));
        bool stopped = controller.StartOrStop();
        fake.Emit(new VoiceRecognitionUpdate("中路没闪", true, 1, "recognizing", ""));
        fake.Complete(new VoiceRecognitionOutcome(false));
        var finalState = await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(started);
        Assert.True(stopped);
        Assert.True(fake.Stopped);
        Assert.Equal(OverlayVoicePhase.Ready, finalState.Phase);
        Assert.Equal("中路没闪", finalState.Text);
        Assert.True(finalState.CanSend);
    }

    [Fact]
    public void Cancel_WhileListening_StopsSessionAndResetsToIdle()
    {
        var fake = new FakeVoiceSession();
        using var controller = new InGameOverlayVoiceController(() => fake);

        controller.StartOrStop();
        controller.Cancel();

        Assert.True(fake.Stopped);
        Assert.Equal(OverlayVoicePhase.Idle, controller.Current.Phase);
        Assert.Equal(string.Empty, controller.Current.Text);
    }

    [Theory]
    [InlineData("/ff 快点", "ff 快点")]
    [InlineData("第一行\r\n第二行", "第一行  第二行")]
    [InlineData("   ", "")]
    public void SanitizeChatText_StripsSlashCommandsAndNewlines(string input, string expected)
    {
        string result = InGameOverlayVoiceController.SanitizeChatText(input);

        Assert.Equal(expected, result);
    }
}
