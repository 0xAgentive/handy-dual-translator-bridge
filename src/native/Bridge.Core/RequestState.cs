namespace HandyLocalChromeTranslatorBridge.Core;

public enum RequestState
{
    Received,
    Validated,
    Queued,
    WaitingForProvider,
    StartingBrowser,
    LoadingPage,
    VerifyingPage,
    SubmittingSource,
    SourceVerified,
    WaitingForResult,
    StabilizingResult,
    ValidatingResult,
    Completed,
    Blocked,
    Failed,
    Cancelled,
    Expired
}

public sealed class RequestStateMachine
{
    private static readonly IReadOnlyDictionary<RequestState, RequestState[]> Allowed = new Dictionary<RequestState, RequestState[]>
    {
        [RequestState.Received] = [RequestState.Validated, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.Validated] = [RequestState.Queued, RequestState.WaitingForProvider, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.Queued] = [RequestState.WaitingForProvider, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.WaitingForProvider] = [RequestState.StartingBrowser, RequestState.LoadingPage, RequestState.VerifyingPage, RequestState.SubmittingSource, RequestState.WaitingForResult, RequestState.Completed, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.StartingBrowser] = [RequestState.LoadingPage, RequestState.VerifyingPage, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.LoadingPage] = [RequestState.VerifyingPage, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.VerifyingPage] = [RequestState.SubmittingSource, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.SubmittingSource] = [RequestState.SourceVerified, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.SourceVerified] = [RequestState.WaitingForResult, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.WaitingForResult] = [RequestState.StabilizingResult, RequestState.ValidatingResult, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.StabilizingResult] = [RequestState.ValidatingResult, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.ValidatingResult] = [RequestState.Completed, RequestState.Blocked, RequestState.Failed, RequestState.Cancelled, RequestState.Expired],
        [RequestState.Completed] = [],
        [RequestState.Blocked] = [],
        [RequestState.Failed] = [],
        [RequestState.Cancelled] = [],
        [RequestState.Expired] = []
    };

    private readonly object _lock = new();
    public RequestState State { get; private set; } = RequestState.Received;
    public bool IsTerminal => State is RequestState.Completed or RequestState.Blocked or RequestState.Failed or RequestState.Cancelled or RequestState.Expired;

    public void TransitionTo(RequestState next)
    {
        lock (_lock)
        {
            if (!Allowed[State].Contains(next))
            {
                throw new BridgeException("INVALID_REQUEST", $"Invalid request state transition {State} -> {next}.");
            }
            State = next;
        }
    }
}
