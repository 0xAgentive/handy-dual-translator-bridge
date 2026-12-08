namespace HandyLocalChromeTranslatorBridge.Core;

internal sealed class TranslationWorkItem : IDisposable
{
    private int _terminal;

    public TranslationWorkItem(TranslationJob job, CancellationTokenSource cancellation)
    {
        Job = job;
        Cancellation = cancellation;
        Completion = new TaskCompletionSource<TranslationOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        State.TransitionTo(RequestState.Validated);
        State.TransitionTo(RequestState.Queued);
    }

    public TranslationJob Job { get; }
    public CancellationTokenSource Cancellation { get; }
    public TaskCompletionSource<TranslationOutcome> Completion { get; }
    public RequestStateMachine State { get; } = new();
    public DateTimeOffset EnqueuedUtc { get; } = DateTimeOffset.UtcNow;
    public bool IsTerminal => Volatile.Read(ref _terminal) != 0;

    public bool TryComplete(TranslationOutcome outcome, RequestState terminalState)
    {
        if (Interlocked.CompareExchange(ref _terminal, 1, 0) != 0)
        {
            return false;
        }
        try
        {
            State.TransitionTo(terminalState);
        }
        catch
        {
            Volatile.Write(ref _terminal, 0);
            throw;
        }
        Completion.TrySetResult(outcome);
        return true;
    }

    public void Dispose() => Cancellation.Dispose();
}
