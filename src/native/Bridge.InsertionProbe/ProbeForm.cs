using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.IO;
using HandyLocalChromeTranslatorBridge.Acceptance;

namespace HandyLocalChromeTranslatorBridge.InsertionProbe;

internal sealed class ProbeForm : Form
{
    private readonly Guid _sessionId;
    private readonly AcceptancePipeClient _client;
    private readonly string _fingerprintKey;
    private readonly Label _state = new();
    private readonly Label _phrase = new();
    private readonly Panel _targetHost = new();
    private TextBoxBase _target = null!;
    private readonly Button _done = new();
    private readonly MenuPopupObserver _menuObserver = new();
    private readonly ForegroundTraceObserver _foregroundObserver = new();
    private readonly CancellationTokenSource _stop = new();
    private Task? _readerTask;
    private ProbeCase? _case;
    private bool _monitoringLate;
    private string? _lateBaseline;
    private bool _lateDeltaObserved;
    private readonly string _sessionDirectory;

    public ProbeForm(Guid sessionId, AcceptancePipeClient client, string fingerprintKey)
    {
        _sessionId = sessionId;
        _client = client;
        _fingerprintKey = fingerprintKey;
        _sessionDirectory = Path.Combine(
            Path.GetTempPath(), "HandyDualTranslatorAcceptance", sessionId.ToString("D"));
        Text = "Handy Insertion Probe — синтетическая приёмка";
        Width = 900;
        Height = 580;
        MinimumSize = new Size(720, 480);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;

        _state.AutoSize = true;
        _state.Font = new Font(Font, FontStyle.Bold);
        _state.Text = "Ожидание команды Owner Acceptance Wizard…";

        _phrase.AutoSize = true;
        _phrase.MaximumSize = new Size(820, 0);
        _phrase.Font = new Font(Font.FontFamily, 13, FontStyle.Regular);
        _phrase.Text = "Здесь появится только синтетическая тестовая фраза.";

        _targetHost.Dock = DockStyle.Fill;
        ConfigureTarget("multiline");

        _done.Text = "Завершить произнесение и начать объективную проверку";
        _done.AutoSize = true;
        _done.Enabled = false;
        _done.Click += OwnerCompletedCase;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(18)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_state, 0, 0);
        layout.Controls.Add(new Label
        {
            Text = "Произнесите показанную фразу после физического нажатия указанной hotkey. Частные тексты не используйте.",
            AutoSize = true,
            MaximumSize = new Size(820, 0),
            Padding = new Padding(0, 8, 0, 8)
        }, 0, 1);
        layout.Controls.Add(_phrase, 0, 2);
        layout.Controls.Add(_targetHost, 0, 3);
        layout.Controls.Add(_done, 0, 4);
        Controls.Add(layout);

        Shown += ProbeShown;
    }

    private async void ProbeShown(object? sender, EventArgs e)
    {
        _readerTask = Task.Run(ReadMessagesAsync);
        var processIdentity = $"insertion-probe|{Environment.ProcessId}";
        var processHash = Sha256(processIdentity);
        try
        {
            await _client.SendAsync(
                "probe_ready",
                null,
                new JsonObject { ["process_hash"] = processHash },
                _stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ReadMessagesAsync()
    {
        try
        {
            await foreach (var message in _client.Messages.ReadAllAsync(_stop.Token))
            {
                if (message.SessionId != _sessionId)
                {
                    continue;
                }
                BeginInvoke((Action)(() => HandleMessage(message)));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async void HandleMessage(AcceptanceProtocolEnvelope message)
    {
        try
        {
            switch (message.Type)
            {
                case "session_hello":
                    return;
                case "case_begin":
                    await BeginCaseAsync(message).ConfigureAwait(true);
                    return;
                case "bridge_terminal":
                    await RecordBridgeTerminalAsync(message).ConfigureAwait(true);
                    return;
                case "case_finalize":
                    await FinalizeCaseAsync(message.CaseId).ConfigureAwait(true);
                    return;
                case "session_finalize":
                    Close();
                    return;
            }
        }
        catch (Exception exception)
        {
            _state.Text = $"Probe error: {exception.GetType().Name}";
            _state.ForeColor = Color.DarkRed;
            _done.Enabled = false;
        }
    }

    private async Task BeginCaseAsync(AcceptanceProtocolEnvelope message)
    {
        if (_case is not null || message.CaseId is null)
        {
            throw new InvalidDataException("Probe received overlapping or unbound case_begin.");
        }

        var promptId = RequiredString(message.Payload, "prompt_id");
        var mode = RequiredString(message.Payload, "mode");
        var targetMode = RequiredString(message.Payload, "target_mode");
        var targetApplication = RequiredString(message.Payload, "target_application");
        var contentLane = RequiredString(message.Payload, "content_lane");
        var expectedMarker = OptionalString(message.Payload, "expected_marker");
        var observationWindowMs = RequiredInt(message.Payload, "observation_window_ms");
        if (!SyntheticAcceptancePhrases.IsKnown(promptId) ||
            mode is not ("translated_success" or "translated_failure" or "ordinary") ||
            targetMode is not ("single_line" or "multiline" or "rich_text") ||
            targetApplication is not ("insertion_probe" or "notepad" or "edge_textarea" or
                "codex_composer" or "vscode_editor") ||
            (targetApplication != "insertion_probe" && mode != "translated_success") ||
            contentLane is not ("physical_marker" or "deterministic_fixture" or "unbound") ||
            (contentLane == "physical_marker") != (expectedMarker is not null) ||
            observationWindowMs is < 5000 or > 45000 ||
            (mode == "translated_failure" && observationWindowMs < 20000))
        {
            throw new InvalidDataException("Probe case_begin payload is invalid.");
        }

        var sentinel = $"⟦HDT-{Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant()}⟧";
        _case = new ProbeCase(
            message.CaseId, mode, promptId, targetMode, targetApplication, observationWindowMs, sentinel);
        ConfigureTarget(targetMode);
        _monitoringLate = false;
        _lateBaseline = null;
        _lateDeltaObserved = false;
        _menuObserver.Reset();
        _target.Text = targetApplication == "insertion_probe" ? sentinel : string.Empty;
        _phrase.Text = expectedMarker is null
            ? SyntheticAcceptancePhrases.Get(promptId)
            : $"{SyntheticAcceptancePhrases.Get(promptId)} {expectedMarker}";
        _state.Text = targetApplication == "insertion_probe"
            ? $"Активный кейс: {message.CaseId}. Поле Probe должно оставаться в фокусе."
            : $"Готовим внешнюю цель {targetApplication}. После открытия не переключайте окно.";
        _state.ForeColor = Color.DarkBlue;
        _done.Text = "Завершить произнесение и начать объективную проверку";
        _done.Enabled = targetApplication == "insertion_probe";
        if (targetApplication == "insertion_probe")
        {
            _target.SelectionStart = _target.TextLength;
            _target.SelectionLength = 0;
            Activate();
            _target.Focus();
            _ = SetForegroundWindow(Handle);
            _case.FocusBefore = FocusObserver.Capture(Handle);
            _foregroundObserver.BeginCase(Handle);
        }
        else
        {
            _case.ExternalTarget = await ExternalTargetObserver.PrepareAsync(
                targetApplication,
                _fingerprintKey,
                _sessionDirectory,
                _stop.Token).ConfigureAwait(true);
            _case.FocusBefore = FocusObserver.Capture(_case.ExternalTarget.WindowHandle);
            _foregroundObserver.BeginCase(_case.ExternalTarget.WindowHandle);
        }
    }

    private async Task RecordBridgeTerminalAsync(AcceptanceProtocolEnvelope message)
    {
        var current = RequireCase(message.CaseId);
        current.BridgeSuccess = RequiredBool(message.Payload, "success");
        current.ExpectedResultHmac = OptionalString(message.Payload, "result_hmac");
        current.ExpectedResultChars = OptionalInt(message.Payload, "result_chars");
        current.ErrorCode = OptionalString(message.Payload, "error_code");
        current.BridgeTerminalSeen = true;
        if (current.ExternalTarget is not null)
        {
            if (!current.BridgeSuccess)
            {
                throw new InvalidDataException("External success target received a failed bridge terminal.");
            }
            await WaitForExternalStableAsync(current).ConfigureAwait(true);
            return;
        }
        if (!current.BridgeSuccess && current.Mode == "translated_failure")
        {
            current.UiWitness = await UiAutomationFailureWitness.ObserveAsync(
                _fingerprintKey,
                current.Clock,
                _stop.Token).ConfigureAwait(true);
            _done.Text = "Я вижу уведомление и доступную кнопку восстановления — проверить отсутствие вставки";
            _done.Enabled = true;
        }
        _state.Text = current.BridgeSuccess
            ? "Bridge завершил перевод. Дождитесь вставки и нажмите кнопку проверки."
            : "Bridge завершил кейс отказом. Убедитесь, что поле не изменилось, и нажмите кнопку проверки.";
    }

    private async void OwnerCompletedCase(object? sender, EventArgs e)
    {
        if (_case is null)
        {
            return;
        }
        if (_case.Mode == "translated_failure")
        {
            if (_case.UiWitness is null)
            {
                _state.Text = "Ждём независимое подтверждение уведомления Handy…";
                return;
            }
            _case.OwnerActionMonotonicMilliseconds = _case.Clock.ElapsedMilliseconds;
        }
        _done.Enabled = false;
        var readback = AcceptanceTargetReadback.Analyze(
            _fingerprintKey,
            _case.Sentinel,
            _target.Text,
            _case.ExpectedResultHmac,
            _case.ExpectedResultChars,
            lateDeltaObserved: false);
        try
        {
            await _client.SendAsync(
                "text_stable",
                _case.CaseId,
                new JsonObject
                {
                    ["delta_hmac"] = readback.DeltaHmac,
                    ["delta_chars"] = readback.DeltaChars
                },
                _stop.Token);
            _state.Text = "Наблюдение late-insertion выполняется автоматически. Не переключайте окно.";
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task WaitForExternalStableAsync(ProbeCase current)
    {
        var target = current.ExternalTarget ??
                     throw new InvalidOperationException("External target observer is missing.");
        var deadline = Stopwatch.StartNew();
        AcceptanceTargetReadbackResult? stable = null;
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            _stop.Token.ThrowIfCancellationRequested();
            var observed = target.Capture(
                _fingerprintKey,
                current.ExpectedResultHmac,
                current.ExpectedResultChars,
                lateDeltaObserved: false);
            if (observed.ObjectiveReadback && observed.LogicalInsertionCount == 1 &&
                string.Equals(observed.DeltaHmac, current.ExpectedResultHmac, StringComparison.Ordinal))
            {
                if (stable is not null && string.Equals(stable.AfterHmac, observed.AfterHmac, StringComparison.Ordinal))
                {
                    current.ExternalStableAfterHmac = observed.AfterHmac;
                    await _client.SendAsync(
                        "text_stable",
                        current.CaseId,
                        new JsonObject
                        {
                            ["delta_hmac"] = observed.DeltaHmac,
                            ["delta_chars"] = observed.DeltaChars
                        },
                        _stop.Token).ConfigureAwait(true);
                    _state.Text = "Внешняя вставка подтверждена. Идёт автоматическая проверка late-insertion.";
                    return;
                }
                stable = observed;
            }
            else
            {
                stable = null;
            }
            await Task.Delay(250, _stop.Token).ConfigureAwait(true);
        }
        throw new TimeoutException("External target did not expose one exact stable translated insertion.");
    }

    private async Task FinalizeCaseAsync(string? caseId)
    {
        var current = RequireCase(caseId);
        _done.Enabled = false;
        _lateDeltaObserved = false;
        AcceptanceTargetReadbackResult targetReadback;
        if (current.ExternalTarget is null)
        {
            _lateBaseline = _target.Text;
            _monitoringLate = true;
            await Task.Delay(current.ObservationWindowMs, _stop.Token).ConfigureAwait(true);
            _monitoringLate = false;
            targetReadback = AcceptanceTargetReadback.Analyze(
                _fingerprintKey,
                current.Sentinel,
                _target.Text,
                current.ExpectedResultHmac,
                current.ExpectedResultChars,
                _lateDeltaObserved);
        }
        else
        {
            var elapsed = Stopwatch.StartNew();
            while (elapsed.ElapsedMilliseconds < current.ObservationWindowMs)
            {
                var observed = current.ExternalTarget.Capture(
                    _fingerprintKey,
                    current.ExpectedResultHmac,
                    current.ExpectedResultChars,
                    lateDeltaObserved: false);
                if (current.ExternalStableAfterHmac is null ||
                    !string.Equals(observed.AfterHmac, current.ExternalStableAfterHmac, StringComparison.Ordinal))
                {
                    _lateDeltaObserved = true;
                }
                await Task.Delay(100, _stop.Token).ConfigureAwait(true);
            }
            targetReadback = current.ExternalTarget.Capture(
                _fingerprintKey,
                current.ExpectedResultHmac,
                current.ExpectedResultChars,
                _lateDeltaObserved);
        }

        var targetWindow = current.ExternalTarget?.WindowHandle ?? Handle;
        current.FocusAfter = FocusObserver.Capture(targetWindow);
        var trace = _foregroundObserver.CompleteCase();
        var focusUnchanged =
                             current.FocusBefore is { IsTargetForeground: true } &&
                             current.FocusAfter is { IsTargetForeground: true } &&
                             string.Equals(current.FocusBefore.ProcessHash, current.FocusAfter.ProcessHash, StringComparison.Ordinal) &&
                             trace.All(item => item.IsTargetForeground);
        var traceJson = new JsonArray(trace.Select(item => (JsonNode)new JsonObject
        {
            ["monotonic_ms"] = item.MonotonicMilliseconds,
            ["process_hash"] = item.ProcessHash,
            ["target_foreground"] = item.IsTargetForeground,
            ["edge_process"] = item.IsEdgeProcess
        }).ToArray());
        var targetKind = current.ExternalTarget?.TargetKind ?? "insertion_probe";
        var observerKind = current.ExternalTarget?.ObserverKind ?? "probe_delta";
        var processIdentityHmac = current.ExternalTarget?.ProcessIdentityHmac ??
                                  AcceptanceFingerprint.Compute(
                                      _fingerprintKey, $"insertion-probe|{Environment.ProcessId}");
        var controlIdentityHmac = current.ExternalTarget?.ControlIdentityHmac ??
                                  AcceptanceFingerprint.Compute(
                                      _fingerprintKey, $"insertion-probe|{current.TargetMode}");
        var ui = current.UiWitness;

        await _client.SendAsync(
            "case_result",
            current.CaseId,
            new JsonObject
            {
                ["logical_insertion_count"] = targetReadback.LogicalInsertionCount,
                ["inserted_delta_hmac"] = targetReadback.DeltaHmac,
                ["inserted_delta_chars"] = targetReadback.DeltaChars,
                ["late_delta_observed"] = _lateDeltaObserved,
                ["late_observation_ms"] = current.ObservationWindowMs,
                ["focus_before_hash"] = current.FocusBefore?.ProcessHash,
                ["focus_after_hash"] = current.FocusAfter?.ProcessHash,
                ["focus_unchanged"] = focusUnchanged,
                ["foreground_trace"] = traceJson,
                ["system_menu_observed"] = _menuObserver.Observed,
                ["edge_visible_windows_before"] = current.FocusBefore?.EdgeVisibleWindows,
                ["edge_visible_windows_after"] = current.FocusAfter?.EdgeVisibleWindows,
                ["target_kind"] = targetKind,
                ["observer_kind"] = observerKind,
                ["target_process_identity_hmac"] = processIdentityHmac,
                ["target_control_identity_hmac"] = controlIdentityHmac,
                ["target_objective_readback"] = targetReadback.ObjectiveReadback,
                ["target_before_hmac"] = targetReadback.BeforeHmac,
                ["target_after_hmac"] = targetReadback.AfterHmac,
                ["target_delta_hmac"] = targetReadback.DeltaHmac,
                ["target_logical_insertion_count"] = targetReadback.LogicalInsertionCount,
                ["owner_confirmation_supplementary"] = current.OwnerActionMonotonicMilliseconds is not null,
                ["ui_notification_observed"] = ui is not null,
                ["ui_recovery_control_observed"] = ui is not null,
                ["ui_process_identity_hmac"] = ui?.ProcessIdentityHmac,
                ["ui_control_identity_hmac"] = ui?.ControlIdentityHmac,
                ["ui_category"] = ui is null ? null : "translation_failure",
                ["ui_error_code"] = ui is null ? null : current.ErrorCode,
                ["ui_visible"] = ui is not null,
                ["ui_enabled"] = ui is not null,
                ["ui_observed_monotonic_ms"] = ui?.ObservedMonotonicMilliseconds,
                ["ui_owner_action_monotonic_ms"] = current.OwnerActionMonotonicMilliseconds,
                ["ui_process_id"] = ui?.ProcessId
            },
            _stop.Token).ConfigureAwait(true);

        if (current.ExternalTarget is not null)
        {
            await current.ExternalTarget.DisposeAsync().ConfigureAwait(true);
        }
        _case = null;
        _target.Clear();
        _phrase.Text = "Кейс завершён. Ожидание следующей синтетической фразы.";
        _state.Text = "Run record передан мастеру только как hashes/counts.";
        _state.ForeColor = Color.DarkGreen;
    }

    private void OnTargetTextChanged(object? sender, EventArgs e)
    {
        if (_monitoringLate && _lateBaseline is not null && !string.Equals(_target.Text, _lateBaseline, StringComparison.Ordinal))
        {
            _lateDeltaObserved = true;
        }
    }

    private ProbeCase RequireCase(string? caseId)
    {
        var current = _case ?? throw new InvalidDataException("Probe has no active case.");
        if (!string.Equals(current.CaseId, caseId, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Probe case id mismatch.");
        }
        return current;
    }

    private void ConfigureTarget(string targetMode)
    {
        if (_target is not null)
        {
            _target.TextChanged -= OnTargetTextChanged;
            _targetHost.Controls.Remove(_target);
            _target.Dispose();
        }
        _target = targetMode switch
        {
            "single_line" => new TextBox
            {
                Multiline = false
            },
            "rich_text" => new RichTextBox
            {
                DetectUrls = false,
                ScrollBars = RichTextBoxScrollBars.Vertical
            },
            _ => new TextBox
            {
                Multiline = true,
                AcceptsReturn = true,
                ScrollBars = ScrollBars.Vertical
            }
        };
        _target.Font = new Font("Segoe UI", 14);
        _target.Dock = DockStyle.Fill;
        _target.TextChanged += OnTargetTextChanged;
        _targetHost.Controls.Add(_target);
    }

    private static string Sha256(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string RequiredString(JsonObject payload, string key) =>
        payload[key] is JsonValue value && value.TryGetValue<string>(out var parsed)
            ? parsed
            : throw new InvalidDataException($"Probe payload field '{key}' must be a string.");

    private static string? OptionalString(JsonObject payload, string key) =>
        payload[key] is null
            ? null
            : payload[key] is JsonValue value && value.TryGetValue<string>(out var parsed)
                ? parsed
                : throw new InvalidDataException($"Probe payload field '{key}' must be string or null.");

    private static int RequiredInt(JsonObject payload, string key) =>
        payload[key] is JsonValue value && value.TryGetValue<int>(out var parsed)
            ? parsed
            : throw new InvalidDataException($"Probe payload field '{key}' must be an integer.");

    private static int? OptionalInt(JsonObject payload, string key) =>
        payload[key] is null
            ? null
            : payload[key] is JsonValue value && value.TryGetValue<int>(out var parsed)
                ? parsed
                : throw new InvalidDataException($"Probe payload field '{key}' must be integer or null.");

    private static bool RequiredBool(JsonObject payload, string key) =>
        payload[key] is JsonValue value && value.TryGetValue<bool>(out var parsed)
            ? parsed
            : throw new InvalidDataException($"Probe payload field '{key}' must be a boolean.");

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _stop.Cancel();
        if (_case?.ExternalTarget is not null)
        {
            _case.ExternalTarget.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _case.ExternalTarget = null;
        }
        _foregroundObserver.Dispose();
        _menuObserver.Dispose();
        if (_readerTask is not null)
        {
            try
            {
                _readerTask.Wait(TimeSpan.FromSeconds(1));
            }
            catch (AggregateException)
            {
            }
        }
        _stop.Dispose();
        base.OnFormClosed(e);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    private sealed class ProbeCase
    {
        public ProbeCase(
            string caseId,
            string mode,
            string promptId,
            string targetMode,
            string targetApplication,
            int observationWindowMs,
            string sentinel)
        {
            CaseId = caseId;
            Mode = mode;
            PromptId = promptId;
            TargetMode = targetMode;
            TargetApplication = targetApplication;
            ObservationWindowMs = observationWindowMs;
            Sentinel = sentinel;
        }

        public string CaseId { get; }
        public string Mode { get; }
        public string PromptId { get; }
        public string TargetMode { get; }
        public string TargetApplication { get; }
        public int ObservationWindowMs { get; }
        public string Sentinel { get; }
        public Stopwatch Clock { get; } = Stopwatch.StartNew();
        public FocusSnapshot? FocusBefore { get; set; }
        public FocusSnapshot? FocusAfter { get; set; }
        public ExternalTargetObserver? ExternalTarget { get; set; }
        public UiAutomationFailureWitnessResult? UiWitness { get; set; }
        public long? OwnerActionMonotonicMilliseconds { get; set; }
        public string? ExternalStableAfterHmac { get; set; }
        public bool BridgeTerminalSeen { get; set; }
        public bool BridgeSuccess { get; set; }
        public string? ExpectedResultHmac { get; set; }
        public int? ExpectedResultChars { get; set; }
        public string? ErrorCode { get; set; }
    }
}
