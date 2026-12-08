using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using HandyLocalChromeTranslatorBridge.Acceptance;
using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.App;

internal sealed class OwnerAcceptanceWizard : Form
{
    private readonly BridgePaths _paths;
    private readonly BridgeConfig _config;
    private readonly string _token;
    private readonly TranslationCoordinator _coordinator;
    private readonly OpenAiCompatServer _server;
    private readonly SafeLogger _logger;
    private readonly ProductReadinessTracker _readiness;
    private readonly AcceptanceRuntime _runtime;
    private readonly Action<bool>? _setHostMinimized;
    private readonly Label _state = new();
    private readonly TextBox _details = new();
    private readonly ListBox _completed = new();
    private readonly Button _action = new();
    private readonly Button _cancel = new();
    private readonly CheckBox _ownerConsent = new();
    private readonly NotifyIcon _notification = new();
    private readonly Queue<AcceptanceCasePlan> _plans = new();
    private readonly HashSet<string> _verifiedProviders = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();
    private readonly string[] _hotkeyCandidates = HandyHotkeyBinding.TranslatedCandidates;
    private CandidateFreezeDocument? _freeze;
    private HandyBaseline? _baseline;
    private AcceptanceSessionHandle? _session;
    private AcceptanceEvidenceWriter? _evidence;
    private AcceptancePipeServer? _pipe;
    private AcceptancePipeServer? _handyPipe;
    private Process? _probe;
    private Task? _pipeReader;
    private Task? _handyPipeReader;
    private CancellationTokenSource? _caseTimeout;
    private AcceptanceCasePlan? _current;
    private int _hotkeyIndex;
    private int _passedCases;
    private int _totalCases;
    private bool _started;
    private bool _textStableSeen;
    private bool _finalizeSent;
    private bool _bridgeTerminalSent;
    private bool _caseTimedOut;
    private bool _acceptanceHandyStarted;

    public OwnerAcceptanceWizard(
        BridgePaths paths,
        BridgeConfig config,
        string token,
        TranslationCoordinator coordinator,
        OpenAiCompatServer server,
        SafeLogger logger,
        ProductReadinessTracker readiness,
        AcceptanceRuntime runtime,
        Action<bool>? setHostMinimized = null)
    {
        _paths = paths;
        _config = config;
        _token = token;
        _coordinator = coordinator;
        _server = server;
        _logger = logger;
        _readiness = readiness;
        _runtime = runtime;
        _setHostMinimized = setHostMinimized;

        Text = "Расширенная проверка — Handy Dual Translator";
        Width = 980;
        Height = 720;
        MinimumSize = new Size(820, 620);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = Color.FromArgb(250, 251, 252);
        ForeColor = Color.FromArgb(24, 32, 45);

        _state.AutoSize = true;
        _state.Font = new Font(Font.FontFamily, 18F, FontStyle.Bold);
        _state.Text = "Расширенная проверка готова к запуску";
        _state.Margin = Padding.Empty;
        _details.Multiline = true;
        _details.ReadOnly = true;
        _details.ScrollBars = ScrollBars.Vertical;
        _details.Dock = DockStyle.Fill;
        _details.Font = new Font(Font.FontFamily, 10.5F);
        _details.BackColor = Color.White;
        _details.ForeColor = Color.FromArgb(50, 60, 74);
        _details.BorderStyle = BorderStyle.None;
        _details.Text =
            "1. Сверим установленное приложение и защищённую резервную копию Handy.\r\n\r\n" +
            "2. Проверим Google Translate Web на короткой синтетической фразе.\r\n\r\n" +
            "3. Убедимся, что горячая клавиша вставляет ровно один перевод и безопасно останавливается при ошибке.\r\n\r\n" +
            "Ваш текст диктовки не читается и не записывается.";
        _completed.Dock = DockStyle.Fill;
        _completed.Font = new Font(Font.FontFamily, 10.5F);
        _completed.BackColor = Color.White;
        _completed.ForeColor = Color.FromArgb(50, 60, 74);
        _completed.BorderStyle = BorderStyle.None;
        _completed.IntegralHeight = false;
        _completed.Items.AddRange(new object[]
        {
            "Шаг 1 из 4. Приложение и резервная копия",
            "Шаг 2 из 4. Переводчик на тестовой фразе",
            "Шаг 3 из 4. Горячая клавиша и одна вставка",
            "Шаг 4 из 4. Безопасная остановка при ошибке"
        });

        _action.Text = "Начать проверку";
        _action.AutoSize = true;
        _action.Enabled = false;
        _action.FlatStyle = FlatStyle.Flat;
        _action.FlatAppearance.BorderSize = 0;
        _action.BackColor = Color.FromArgb(16, 107, 216);
        _action.ForeColor = Color.White;
        _action.Font = new Font(Font, FontStyle.Bold);
        _action.Padding = new Padding(14, 7, 14, 7);
        _action.EnabledChanged += (_, _) => UpdateActionButtonAppearance();
        _action.Click += ActionClicked;
        _cancel.Text = "Вернуться на главный экран";
        _cancel.AutoSize = true;
        _cancel.FlatStyle = FlatStyle.Flat;
        _cancel.FlatAppearance.BorderColor = Color.FromArgb(198, 205, 215);
        _cancel.BackColor = Color.White;
        _cancel.ForeColor = Color.FromArgb(24, 32, 45);
        _cancel.Padding = new Padding(12, 6, 12, 6);
        _cancel.MinimumSize = new Size(0, 38);
        _cancel.Click += (_, _) => Close();
        _ownerConsent.AutoSize = true;
        _ownerConsent.Text =
            "Я разрешаю использовать тестовую фразу в Google Translate Web и проверить компоненты этого приложения.";
        _ownerConsent.CheckedChanged += (_, _) =>
        {
            if (!_started)
            {
                _action.Enabled = _ownerConsent.Checked;
            }
        };

        var isPreviewBuild = BridgeConstants.ProductVersion.Contains("-alpha.", StringComparison.Ordinal);
        if (isPreviewBuild)
        {
            _state.Text = "Release-проверка не требуется для preview";
            _details.Text =
                $"Версия {BridgeConstants.ProductVersion} предназначена для проверки UX и обычного подключения.\r\n\r\n" +
                "Физическая приёмка с report и ledger запускается только для замороженного release candidate, " +
                "когда его точные файлы и защищённая резервная копия уже зафиксированы.\r\n\r\n" +
                "Для этой preview достаточно завершить три шага подключения на главном экране.";
            _completed.Items.Clear();
            _completed.Items.AddRange(new object[]
            {
                "Базовая настройка выполняется на главном экране.",
                "Физическая приёмка потребуется только замороженному RC.",
                "Обычная работа preview от release-статуса не зависит."
            });
            _ownerConsent.Text = "Физическая RC-приёмка станет доступна в замороженном кандидате.";
            _ownerConsent.Enabled = false;
            _action.Text = "Недоступно в preview";
            _action.Enabled = false;
        }

        var heroCopy = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            BackColor = Color.FromArgb(239, 246, 255)
        };
        heroCopy.Controls.Add(_state, 0, 0);
        heroCopy.Controls.Add(new Label
        {
            Text = isPreviewBuild
                ? "Базовое подключение уже проверяется на главном экране."
                : "Она запускается только по вашему действию и использует безопасную тестовую фразу.",
            AutoSize = true,
            ForeColor = Color.FromArgb(73, 85, 103),
            Margin = new Padding(0, 8, 0, 0)
        }, 0, 1);
        var hero = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 102,
            Padding = new Padding(20, 18, 20, 16),
            BackColor = Color.FromArgb(239, 246, 255),
            Margin = new Padding(0, 0, 0, 14)
        };
        hero.Controls.Add(heroCopy);

        var consent = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Padding = new Padding(16, 13, 16, 13),
            BackColor = Color.FromArgb(245, 248, 252),
            Margin = new Padding(0, 0, 0, 12)
        };
        consent.Controls.Add(_ownerConsent);
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = Padding.Empty,
            Margin = Padding.Empty
        };
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_action);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(34, 24, 34, 22),
            BackColor = Color.FromArgb(250, 251, 252)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 116));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(hero, 0, 0);
        layout.Controls.Add(Section("Что будет проверено", _details), 0, 1);
        layout.Controls.Add(Section("Четыре понятных шага", _completed), 0, 2);
        layout.Controls.Add(consent, 0, 3);
        layout.Controls.Add(buttons, 0, 4);
        Controls.Add(layout);

        _notification.Icon = SystemIcons.Information;
        _notification.Visible = true;
        _notification.Text = "Handy Owner Acceptance";
        _runtime.CaseUpdated += RuntimeCaseUpdated;
        FormClosing += WizardClosing;
        UpdateActionButtonAppearance();
    }

    private void UpdateActionButtonAppearance()
    {
        _action.BackColor = _action.Enabled
            ? Color.FromArgb(16, 107, 216)
            : Color.FromArgb(229, 233, 239);
        _action.ForeColor = _action.Enabled
            ? Color.White
            : Color.FromArgb(117, 126, 140);
    }

    private Control Section(string title, Control content)
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(18, 14, 18, 16),
            BackColor = Color.White,
            Margin = new Padding(0, 0, 0, 12)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Font = new Font(Font.FontFamily, 11F, FontStyle.Bold),
            ForeColor = Color.FromArgb(24, 32, 45),
            Margin = new Padding(0, 0, 0, 10)
        }, 0, 0);
        layout.Controls.Add(content, 0, 1);
        return layout;
    }

    private async void ActionClicked(object? sender, EventArgs e)
    {
        _action.Enabled = false;
        try
        {
            if (!_started)
            {
                if (!_ownerConsent.Checked)
                {
                    throw new BridgeException("CONFIGURATION_INVALID", "Owner acceptance consent is required before preflight.");
                }
                await StartAsync();
                return;
            }
            await StartNextAsync();
        }
        catch (Exception exception)
        {
            FailWizard(exception);
        }
    }

    private async Task StartAsync()
    {
        _state.Text = "Проверяем приложение, резервную копию, Handy и переводчик…";
        _freeze = await Task.Run(Preflight, _stop.Token);
        _baseline = HandyEnvironment.Detect();
        _session = _runtime.BeginSession(TimeSpan.FromHours(4));
        var sessionRoot = Path.Combine(_paths.AcceptanceDirectory, "sessions", _session.SessionId.ToString("D"));
        _evidence = new AcceptanceEvidenceWriter(sessionRoot);
        _pipe = new AcceptancePipeServer(_session.SessionId, _session.Token);
        _handyPipe = new AcceptancePipeServer(_session.SessionId, _session.Token, "handy");
        await StopExactHandyAsync(_baseline);
        StartHandyForAcceptance(_baseline, _session, _handyPipe.PipeName);
        _acceptanceHandyStarted = true;
        StartProbe(_session.SessionId, _pipe.PipeName, _session.Token, _session.FingerprintKey);
        using (var connectionTimeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
        {
            connectionTimeout.CancelAfter(TimeSpan.FromSeconds(20));
            await Task.WhenAll(
                _pipe.WaitForConnectionAsync(connectionTimeout.Token),
                _handyPipe.WaitForConnectionAsync(connectionTimeout.Token));
            var hello = await _pipe.Messages.ReadAsync(connectionTimeout.Token);
            var ready = await _pipe.Messages.ReadAsync(connectionTimeout.Token);
            var handyHello = await _handyPipe.Messages.ReadAsync(connectionTimeout.Token);
            if (hello.Type != "session_hello" || ready.Type != "probe_ready" ||
                handyHello.Type != "session_hello" || !_pipe.IsAuthenticated || !_handyPipe.IsAuthenticated)
            {
                throw new InvalidDataException("Probe or Handy did not complete the authenticated acceptance handshake.");
            }
            _runtime.SetHandyChannelAuthenticated(_session.SessionId, _session.Token);
        }
        _pipeReader = Task.Run(ReadPipeAsync);
        var connectedHandyPipe = _handyPipe ?? throw new InvalidOperationException("Handy acceptance pipe is missing.");
        _handyPipeReader = Task.Run(() => ReadHandyPipeAsync(connectedHandyPipe));
        await VerifyProviderAsync(BridgeConstants.GoogleTranslateWebProviderId);
        _started = true;
        _ownerConsent.Enabled = false;
        _details.Text = BuildPreflightText(_freeze, _baseline, _session);
        _state.Text = "Предварительная проверка пройдена. Далее проверим горячую клавишу.";
        _action.Text = "Начать проверку горячей клавиши";
        _action.Enabled = true;
    }

    private CandidateFreezeDocument Preflight()
    {
        if (_runtime.IsActive || !_server.IsRunning)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Acceptance mode is already active or the bridge listener is down.");
        }
        _config.Validate();
        var freeze = CandidateFreezeDocument.Load(_paths.CandidateFreezePath);
        var bridgePath = Path.Combine(AppContext.BaseDirectory, "HandyLocalChromeTranslatorBridge.exe");
        var probePath = ResolveProbePath();
        var handy = HandyEnvironment.Detect();
        var handyPath = handy.InstallPath is null ? null : Path.Combine(handy.InstallPath, "handy.exe");
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "schemas", "config.schema.v4.json");
        var protectedDirectory = Path.Combine(_paths.AcceptanceDirectory, "protected");
        var originalHandy = Path.Combine(protectedDirectory, "handy-original.exe");
        var originalSettings = Path.Combine(protectedDirectory, "settings-original.json");
        if (!File.Exists(bridgePath) || CandidateFreezeDocument.HashFile(bridgePath) != freeze.Candidate.BridgeSha256 ||
            !File.Exists(probePath) || CandidateFreezeDocument.HashFile(probePath) != freeze.Candidate.AcceptanceProbeSha256 ||
            handyPath is null || !File.Exists(handyPath) || CandidateFreezeDocument.HashFile(handyPath) != freeze.Candidate.HandySha256 ||
            !File.Exists(schemaPath) || CandidateFreezeDocument.HashFile(schemaPath) != freeze.Candidate.ConfigSha256 ||
            !File.Exists(originalHandy) || CandidateFreezeDocument.HashFile(originalHandy) != freeze.OriginalHandySha256 ||
            !File.Exists(originalSettings) || CandidateFreezeDocument.HashFile(originalSettings) != freeze.OriginalSettingsSha256 ||
            handy.ConfigPath is null || !File.Exists(handy.ConfigPath) ||
            HandyHotkeyBinding.Parse(handy.TranscribeHotkey ?? string.Empty).Canonical != HandyHotkeyBinding.Parse(freeze.OrdinaryBinding).Canonical)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Frozen candidate, protected backup or ordinary binding does not match preflight identity.");
        }
        return freeze;
    }

    private async Task StartNextAsync()
    {
        if (_current is not null)
        {
            throw new InvalidOperationException("The previous acceptance case is still active.");
        }

        if (_hotkeyIndex < _hotkeyCandidates.Length && _plans.Count == 0)
        {
            var candidate = _hotkeyCandidates[_hotkeyIndex];
            await ApplyTranslatedHotkeyAsync(candidate);
            await BeginCaseAsync(new AcceptanceCasePlan(
                $"hotkey.candidate.{_hotkeyIndex + 1:D2}",
                "short.1",
                "translated_success",
                BridgeConstants.GoogleTranslateWebProviderId,
                AcceptanceFaultIds.None,
                candidate));
            return;
        }

        if (_plans.Count == 0)
        {
            await FinishAsync();
            return;
        }
        await BeginCaseAsync(_plans.Dequeue());
    }

    private async Task BeginCaseAsync(AcceptanceCasePlan plan)
    {
        var session = _session ?? throw new InvalidOperationException("Acceptance session is missing.");
        if (plan.ProviderId != "ordinary_handy")
        {
            await SelectAndVerifyProviderAsync(plan.ProviderId);
        }

        _runtime.BeginCase(session.SessionId, session.Token, plan.CaseId, plan.ProviderId, plan.FaultId);
        _current = plan;
        _textStableSeen = false;
        _finalizeSent = false;
        _bridgeTerminalSent = false;
        _caseTimedOut = false;
        _caseTimeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _ = WatchCaseTimeoutAsync(plan, _caseTimeout.Token);

        _state.Text = $"Кейс {plan.CaseId} — {ProgressText()}";
        _details.Text = BuildCaseInstructions(plan);
        if (plan.UseProbe)
        {
            var pipe = _pipe ?? throw new InvalidOperationException("Acceptance pipe is missing.");
            var payload = new JsonObject
            {
                ["mode"] = plan.Mode,
                ["observation_window_ms"] = plan.ObservationWindowMs,
                ["prompt_id"] = plan.PromptId,
                ["target_mode"] = plan.TargetMode,
                ["target_application"] = plan.TargetApplication,
                ["content_lane"] = plan.ContentLane,
                ["expected_marker"] = plan.EffectiveMarker
            };
            await pipe.SendAsync(
                "case_begin",
                plan.CaseId,
                (JsonObject)payload.DeepClone(),
                _stop.Token);
            await (_handyPipe ?? throw new InvalidOperationException("Handy acceptance pipe is missing."))
                .SendAsync("case_begin", plan.CaseId, payload, _stop.Token);
            _action.Text = plan.TargetApplication == "insertion_probe"
                ? "Кейс выполняется в защищённом поле проверки"
                : $"Кейс выполняется: {TargetApplicationLabel(plan.TargetApplication)}";
            _action.Enabled = false;
        }
        else
        {
            throw new InvalidDataException("P0 acceptance requires an objective controlled target adapter.");
        }
    }

    private async Task ReadPipeAsync()
    {
        var pipe = _pipe ?? throw new InvalidOperationException("Acceptance pipe is missing.");
        try
        {
            await foreach (var message in pipe.Messages.ReadAllAsync(_stop.Token))
            {
                BeginInvoke((Action)(() => _ = HandleProbeMessageAsync(message)));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ReadHandyPipeAsync(AcceptancePipeServer pipe)
    {
        var session = _session ?? throw new InvalidOperationException("Acceptance session is missing.");
        try
        {
            await foreach (var message in pipe.Messages.ReadAllAsync(_stop.Token))
            {
                if (message.Type == "session_hello")
                {
                    continue;
                }
                try
                {
                    if (message.Type != "handy_event" || message.CaseId is null ||
                        message.Payload["event"] is not JsonObject eventObject)
                    {
                        throw new InvalidDataException("Unexpected Handy acceptance message.");
                    }
                    var value = HandyAcceptanceEvent.Parse(eventObject.ToJsonString());
                    if (!string.Equals(value.CaseId, message.CaseId, StringComparison.Ordinal))
                    {
                        throw new InvalidDataException("Handy event wrapper case mismatch.");
                    }
                    _runtime.ObserveHandyEvent(session.SessionId, session.Token, value);
                }
                catch (InvalidDataException)
                {
                    _runtime.RecordRejectedHandyEvent(session.SessionId, session.Token, "invalid_or_unbound_event");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task HandleProbeMessageAsync(AcceptanceProtocolEnvelope message)
    {
        var current = _current;
        if (current is null || message.CaseId != current.CaseId)
        {
            return;
        }
        if (message.Type == "text_stable")
        {
            _textStableSeen = true;
            await TryFinalizeProbeAsync();
        }
        else if (message.Type == "case_result")
        {
            await CompleteProbeCaseAsync(message.Payload);
        }
    }

    private void RuntimeCaseUpdated(object? sender, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }
        BeginInvoke((Action)(() => _ = HandleRuntimeUpdateAsync()));
    }

    private async Task HandleRuntimeUpdateAsync()
    {
        var current = _current;
        var snapshot = _runtime.SnapshotCase();
        if (current is null || snapshot is null || snapshot.CaseId != current.CaseId)
        {
            return;
        }
        if (snapshot.Terminals.Count > 0 && !_bridgeTerminalSent)
        {
            _bridgeTerminalSent = true;
            var terminal = snapshot.Terminals[0];
            if (current.UseProbe)
            {
                var pipe = _pipe ?? throw new InvalidOperationException("Acceptance pipe is missing.");
                await pipe.SendAsync(
                    "bridge_terminal",
                    current.CaseId,
                    new JsonObject
                    {
                        ["success"] = terminal.Success,
                        ["result_hmac"] = terminal.ResultFingerprint,
                        ["result_chars"] = terminal.ResultChars,
                        ["error_code"] = terminal.ErrorCode
                    },
                    _stop.Token);
                await TryFinalizeProbeAsync();
            }
            else
            {
                throw new InvalidDataException("Non-objective P0 target adapters are forbidden.");
            }
        }
    }

    private async Task TryFinalizeProbeAsync()
    {
        var current = _current;
        if (current is null || !current.UseProbe || _finalizeSent ||
            (!_textStableSeen && !_caseTimedOut))
        {
            return;
        }
        var snapshot = _runtime.SnapshotCase();
        if (current.Mode != "ordinary" && snapshot?.Terminals.Count == 0 && !_caseTimedOut)
        {
            return;
        }
        if (!_bridgeTerminalSent && current.Mode != "ordinary")
        {
            var pipe = _pipe ?? throw new InvalidOperationException("Acceptance pipe is missing.");
            await pipe.SendAsync(
                "bridge_terminal",
                current.CaseId,
                new JsonObject
                {
                    ["success"] = false,
                    ["result_hmac"] = null,
                    ["result_chars"] = null,
                    ["error_code"] = "HOTKEY_NO_REQUEST"
                },
                _stop.Token);
            _bridgeTerminalSent = true;
        }
        _finalizeSent = true;
        await (_pipe ?? throw new InvalidOperationException("Acceptance pipe is missing."))
            .SendAsync("case_finalize", current.CaseId, new JsonObject(), _stop.Token);
        await (_handyPipe ?? throw new InvalidOperationException("Handy acceptance pipe is missing."))
            .SendAsync("case_finalize", current.CaseId, new JsonObject(), _stop.Token);
    }

    private Task CompleteProbeCaseAsync(JsonObject probeResult)
    {
        var current = _current ?? throw new InvalidOperationException("Acceptance case is missing.");
        var session = _session ?? throw new InvalidOperationException("Acceptance session is missing.");
        _caseTimeout?.Cancel();
        var snapshot = _runtime.CompleteCase(session.SessionId, session.Token);
        var record = BuildProbeRecord(current, snapshot, probeResult);
        var written = (_evidence ?? throw new InvalidOperationException("Acceptance writer is missing.")).Write(record);
        var passed = written.Outcome.GateStatus == "pass";
        CompleteCaseUi(current, written, passed);

        if (current.CaseId.StartsWith("hotkey.candidate.", StringComparison.Ordinal))
        {
            if (passed)
            {
                var effective = current.HotkeyCandidate ?? throw new InvalidOperationException("Hotkey candidate is missing.");
                foreach (var plan in AcceptanceCasePlan.PhysicalCases(effective))
                {
                    _plans.Enqueue(plan);
                }
                _totalCases = _passedCases + _plans.Count;
                _hotkeyIndex = _hotkeyCandidates.Length;
            }
            else
            {
                _hotkeyIndex++;
                if (_hotkeyIndex >= _hotkeyCandidates.Length)
                {
                    throw new BridgeException("HOTKEY_CONFLICT", "No pre-authorized translated hotkey candidate passed the physical test.");
                }
            }
        }
        return Task.CompletedTask;
    }

    private void CompleteCaseUi(AcceptanceCasePlan plan, AcceptanceRunRecord record, bool passed)
    {
        _completed.Items.Add($"{(passed ? "PASS" : "FAIL")}  {plan.CaseId}  {record.Evidence.RecordSha256}");
        if (passed)
        {
            _passedCases++;
        }
        _current = null;
        _caseTimeout?.Dispose();
        _caseTimeout = null;
        if (_setHostMinimized is null)
        {
            WindowState = FormWindowState.Normal;
            Activate();
        }
        else
        {
            _setHostMinimized(false);
        }
        _state.Text = passed
            ? $"PASS {plan.CaseId}. {ProgressText()}"
            : $"FAIL {plan.CaseId}. Запись сохранена; кейс будет повторён или выбран следующий hotkey.";
        _action.Text = passed ? "Продолжить" : "Продолжить / повторить";
        if (!passed && plan.Attempt < 2 && !plan.CaseId.StartsWith("hotkey.candidate.", StringComparison.Ordinal))
        {
            _plans.Enqueue(plan.Retry());
        }
        _action.Enabled = true;
    }

    private async Task WatchCaseTimeoutAsync(AcceptanceCasePlan plan, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(75), cancellationToken);
            if (IsDisposed)
            {
                return;
            }
            BeginInvoke((Action)(() => _ = TimeoutCaseAsync(plan)));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task TimeoutCaseAsync(AcceptanceCasePlan plan)
    {
        if (_current?.CaseId != plan.CaseId)
        {
            return;
        }
        _caseTimedOut = true;
        if (plan.UseProbe)
        {
            await TryFinalizeProbeAsync();
        }
        else
        {
            throw new BridgeException("TRANSLATION_TIMEOUT", "External smoke timed out before a correlated terminal result.");
        }
    }

    private async Task SelectAndVerifyProviderAsync(string providerId)
    {
        if (_config.SelectedProvider != providerId)
        {
            _config.SelectedProvider = providerId;
            BridgeConfig.SaveAtomic(_paths.ConfigPath, _config);
        }
        await VerifyProviderAsync(providerId);
    }

    private async Task VerifyProviderAsync(string providerId)
    {
        if (_verifiedProviders.Contains(providerId))
        {
            return;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(65));
        await _coordinator.InitializeProviderAsync(providerId, timeout.Token);
        var outcome = await _coordinator.SelfTestProviderAsync(providerId, timeout.Token);
        if (!outcome.Success)
        {
            throw new BridgeException(outcome.ErrorCode ?? "INTERNAL_ERROR", "Acceptance provider preflight failed.");
        }
        _verifiedProviders.Add(providerId);
    }

    private async Task ApplyTranslatedHotkeyAsync(string candidate)
    {
        var baseline = HandyEnvironment.Detect();
        var canonical = HandyHotkeyBinding.Parse(candidate).Canonical;
        HandyHotkeyBinding.RequireDistinct(
            baseline.TranscribeHotkey ?? throw new BridgeException("HANDY_CONFIGURATION_INVALID", "Ordinary Handy binding is missing."),
            canonical);
        if (HandyHotkeyBinding.TryParse(baseline.PostProcessHotkey, out var current) && current?.Canonical == canonical)
        {
            return;
        }
        await StopExactHandyAsync(baseline);
        var request = new HandyConfigurationRequest(
            HandyEnvironment.SettingsPath,
            _server.BaseUrl,
            _token,
            effectiveTranslatedHotkey: canonical);
        var plan = HandyConfigurationTransaction.Analyze(request);
        if (!plan.CanApply)
        {
            throw new BridgeException(plan.BlockingErrorCode ?? "HANDY_TRANSACTION_FAILED", "Handy hotkey plan is blocked.");
        }
        var previous = baseline.PostProcessHotkey;
        var applied = HandyConfigurationTransaction.Apply(request, plan);
        HandyTransactionReceiptStore.Save(_paths.HandyTransactionReceiptPath, applied, previous, canonical);
        _config.Handy.TranslatedHotkeyEffective = canonical;
        BridgeConfig.SaveAtomic(_paths.ConfigPath, _config);
        _readiness.RecordHandyConfiguration(applied.AppliedSha256, translatedHotkeyConfigured: true);
        await RestartHandyForAcceptanceAsync(baseline);
    }

    private static async Task StopExactHandyAsync(HandyBaseline baseline)
    {
        if (baseline.InstallPath is null)
        {
            throw new BridgeException("HANDY_NOT_FOUND", "Handy installation is missing.");
        }
        var expected = Path.GetFullPath(Path.Combine(baseline.InstallPath, "handy.exe"));
        foreach (var process in Process.GetProcessesByName("handy"))
        {
            using (process)
            {
                string? actual = null;
                try
                {
                    actual = process.MainModule?.FileName;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }
                if (actual is null || !string.Equals(Path.GetFullPath(actual), expected, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                process.Kill(entireProcessTree: false);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
    }

    private static void StartHandy(HandyBaseline baseline)
    {
        var path = baseline.InstallPath is null ? null : Path.Combine(baseline.InstallPath, "handy.exe");
        if (path is null || !File.Exists(path))
        {
            throw new BridgeException("HANDY_NOT_FOUND", "Handy executable is missing.");
        }
        _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private static void StartHandyForAcceptance(
        HandyBaseline baseline,
        AcceptanceSessionHandle session,
        string pipeName)
    {
        var path = baseline.InstallPath is null ? null : Path.Combine(baseline.InstallPath, "handy.exe");
        if (path is null || !File.Exists(path))
        {
            throw new BridgeException("HANDY_NOT_FOUND", "Handy executable is missing.");
        }
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = false
        };
        start.Environment[AcceptanceProtocol.HandyPipeEnvironmentVariable] = pipeName;
        start.Environment[AcceptanceProtocol.HandySessionEnvironmentVariable] = session.SessionId.ToString("D");
        start.Environment[AcceptanceProtocol.ProbeTokenEnvironmentVariable] = session.Token;
        start.Environment[AcceptanceProtocol.FingerprintKeyEnvironmentVariable] = session.FingerprintKey;
        _ = Process.Start(start) ?? throw new InvalidOperationException("Acceptance-enabled Handy did not start.");
    }

    private async Task RestartHandyForAcceptanceAsync(HandyBaseline baseline)
    {
        var session = _session ?? throw new InvalidOperationException("Acceptance session is missing.");
        if (_handyPipe is not null)
        {
            await _handyPipe.DisposeAsync();
            _handyPipe = null;
        }
        if (_handyPipeReader is not null)
        {
            try
            {
                await _handyPipeReader;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException)
            {
            }
            _handyPipeReader = null;
        }

        var pipe = new AcceptancePipeServer(session.SessionId, session.Token, "handy");
        _handyPipe = pipe;
        StartHandyForAcceptance(baseline, session, pipe.PipeName);
        _acceptanceHandyStarted = true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        await pipe.WaitForConnectionAsync(timeout.Token);
        var hello = await pipe.Messages.ReadAsync(timeout.Token);
        if (hello.Type != "session_hello" || !pipe.IsAuthenticated)
        {
            throw new InvalidDataException("Restarted Handy did not authenticate its acceptance channel.");
        }
        _runtime.SetHandyChannelAuthenticated(session.SessionId, session.Token);
        _handyPipeReader = Task.Run(() => ReadHandyPipeAsync(pipe));
        await Task.Delay(TimeSpan.FromSeconds(2), _stop.Token);
    }

    private void StartProbe(Guid sessionId, string pipeName, string token, string fingerprintKey)
    {
        var path = ResolveProbePath();
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = false
        };
        start.ArgumentList.Add("--session");
        start.ArgumentList.Add(sessionId.ToString("D"));
        start.ArgumentList.Add("--pipe");
        start.ArgumentList.Add(pipeName);
        start.Environment[AcceptanceProtocol.ProbeTokenEnvironmentVariable] = token;
        start.Environment[AcceptanceProtocol.FingerprintKeyEnvironmentVariable] = fingerprintKey;
        _probe = Process.Start(start) ?? throw new InvalidOperationException("Insertion Probe did not start.");
    }

    private static string ResolveProbePath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "tools", "acceptance", "HandyDualTranslatorInsertionProbe.exe"),
            Path.Combine(AppContext.BaseDirectory, "HandyDualTranslatorInsertionProbe.exe")
        };
        return candidates.FirstOrDefault(File.Exists)
               ?? throw new FileNotFoundException("Insertion Probe executable is missing.");
    }

    private AcceptanceRunRecord BuildProbeRecord(
        AcceptanceCasePlan plan,
        AcceptanceCaseSnapshot snapshot,
        JsonObject probe)
    {
        var request = snapshot.Requests.FirstOrDefault();
        var terminal = snapshot.Terminals.FirstOrDefault();
        var insertionCount = RequiredInt(probe, "logical_insertion_count");
        var insertedHmac = OptionalString(probe, "inserted_delta_hmac");
        var insertedChars = RequiredInt(probe, "inserted_delta_chars");
        var late = RequiredBool(probe, "late_delta_observed");
        var focusUnchanged = RequiredBool(probe, "focus_unchanged");
        var menu = RequiredBool(probe, "system_menu_observed");
        return CreateRecord(
            plan,
            snapshot,
            request,
            terminal,
            insertionCount,
            insertedHmac,
            insertedChars,
            late,
            OptionalString(probe, "focus_before_hash"),
            OptionalString(probe, "focus_after_hash"),
            focusUnchanged,
            RequiredInt(probe, "edge_visible_windows_before"),
            RequiredInt(probe, "edge_visible_windows_after"),
            menu,
            RequiredForegroundTrace(probe),
            RequiredInt(probe, "late_observation_ms"),
            probe);
    }

    private AcceptanceRunRecord CreateRecord(
        AcceptanceCasePlan plan,
        AcceptanceCaseSnapshot snapshot,
        AcceptanceRequestMetadata? request,
        AcceptanceTerminalMetadata? terminal,
        int insertionCount,
        string? insertedHmac,
        int insertedChars,
        bool late,
        string? focusBefore,
        string? focusAfter,
        bool focusUnchanged,
        int edgeBefore,
        int edgeAfter,
        bool menu,
        IReadOnlyList<AcceptanceForegroundEventRecord> foregroundTrace,
        int observationWindowMs,
        JsonObject probe)
    {
        var freeze = _freeze ?? throw new InvalidOperationException("Candidate freeze is missing.");
        var session = _session ?? throw new InvalidOperationException("Acceptance session is missing.");
        var baseline = HandyEnvironment.Detect();
        var runId = Guid.NewGuid();
        var telemetry = AcceptanceHandyTelemetryRecord.FromEvents(
            snapshot.HandyEvents,
            snapshot.HandyChannelAuthenticated);
        var physicalKeypress = telemetry.TriggerOrigin == "global_shortcut" &&
                               telemetry.ChannelAuthenticated;
        var notification = telemetry.NotificationEventCount == 1;
        var recovery = telemetry.RecoveryEventCount == 1;
        var status = plan.Mode == "ordinary" || terminal?.Success == true
            ? "success"
            : terminal is not null ? "blocked" : _caseTimedOut ? "expired" : "failed";
        var freezeSha256 = CandidateFreezeDocument.HashFile(_paths.CandidateFreezePath);
        var expectedMarkerHmac = plan.EffectiveMarker is null
            ? null
            : AcceptanceFingerprint.Compute(session.FingerprintKey, plan.EffectiveMarker);
        var record = new AcceptanceRunRecord(
            "3.0",
            AcceptanceFingerprint.Algorithm,
            freezeSha256,
            runId,
            plan.CaseId,
            snapshot.SessionId,
            snapshot.StartedAtUtc,
            DateTimeOffset.UtcNow,
            freeze.Candidate,
            new AcceptanceEnvironmentRecord(
                Environment.OSVersion.VersionString,
                terminal?.BrowserVersion ?? "not_evaluated",
                "owner_current_account",
                plan.TargetApplication ?? "insertion_probe",
                plan.TargetMode),
            new AcceptanceRouteRecord(
                plan.ProviderId,
                plan.ProviderId == "ordinary_handy" ? null : BridgeConstants.SelectedModelId,
                false,
                plan.ProviderId switch
                {
                    "ordinary_handy" => "handy_local_asr",
                    BridgeConstants.ChromiumLocalProviderId => "translator_api",
                    _ => "browser_input"
                }),
            new AcceptanceHandyRecord(
                baseline.Version ?? "0.9.4",
                baseline.TranscribeHotkey ?? freeze.OrdinaryBinding,
                baseline.PostProcessHotkey,
                "block",
                telemetry,
                snapshot.RejectedHandyEvents),
            new AcceptanceHotkeyRecord(
                physicalKeypress,
                telemetry.TriggerOrigin,
                menu,
                telemetry.GlobalShortcutCallbackCount,
                telemetry.RecordingStartedCount,
                telemetry.PostprocessRequestCount,
                telemetry.RepeatDetected,
                plan.HotkeyCandidate,
                baseline.PostProcessHotkey,
                plan.ProviderId == "ordinary_handy" || baseline.PostProcessHotkey == plan.HotkeyCandidate,
                plan.Attempt),
            new AcceptanceFocusRecord(
                focusBefore,
                focusAfter,
                focusUnchanged,
                edgeBefore,
                edgeAfter,
                menu,
                foregroundTrace),
            new AcceptanceRequestRecord(
                ParseGuid(request?.RequestId),
                ParseGuid(terminal?.GenerationId),
                snapshot.Requests.Count,
                snapshot.Terminals.Count,
                request?.SourceHash,
                terminal?.ResultHash,
                request?.SourceFingerprint,
                terminal?.ResultFingerprint,
                terminal?.SourceReadbackHash,
                terminal?.PageResultHash,
                terminal?.WitnessResultHash,
                terminal?.RuntimeVersion,
                terminal?.TargetMutationObserved),
            new AcceptanceInsertionRecord(
                insertionCount,
                insertedHmac,
                insertedChars,
                late,
                observationWindowMs),
            new AcceptanceTargetWitnessRecord(
                RequiredString(probe, "target_kind"),
                RequiredString(probe, "observer_kind"),
                OptionalString(probe, "target_process_identity_hmac"),
                OptionalString(probe, "target_control_identity_hmac"),
                RequiredBool(probe, "target_objective_readback"),
                OptionalString(probe, "target_before_hmac"),
                OptionalString(probe, "target_after_hmac"),
                OptionalString(probe, "target_delta_hmac"),
                RequiredInt(probe, "target_logical_insertion_count"),
                RequiredBool(probe, "owner_confirmation_supplementary")),
            new AcceptanceContentBindingRecord(
                plan.ContentLane,
                expectedMarkerHmac,
                telemetry.MarkerHmac,
                expectedMarkerHmac is not null && expectedMarkerHmac == telemetry.MarkerHmac,
                null,
                null),
            new AcceptanceUiWitnessRecord(
                notification,
                recovery,
                RequiredBool(probe, "ui_notification_observed"),
                RequiredBool(probe, "ui_recovery_control_observed"),
                OptionalString(probe, "ui_process_identity_hmac"),
                OptionalString(probe, "ui_control_identity_hmac"),
                OptionalString(probe, "ui_category"),
                OptionalString(probe, "ui_error_code"),
                RequiredBool(probe, "ui_visible"),
                RequiredBool(probe, "ui_enabled"),
                OptionalLong(probe, "ui_observed_monotonic_ms"),
                OptionalLong(probe, "ui_owner_action_monotonic_ms")),
            new AcceptanceFaultRecord(plan.FaultId, true, snapshot.FaultExpiredAfterCase),
            new AcceptanceOutcomeRecord(
                status,
                terminal?.ErrorCode ?? (_caseTimedOut ? "TRANSLATION_TIMEOUT" : null),
                plan.Attempt >= 2,
                "fail",
                "Objective correlation did not satisfy every required authority source."),
            new AcceptancePrivacyRecord(),
            new AcceptanceEvidenceRecord(
                null,
                null,
                null,
                [$"acceptance/runs/{runId:D}.json"]));
        record.Validate();
        var passed = record with
        {
            Outcome = record.Outcome with
            {
                CriticalFailure = false,
                GateStatus = "pass",
                AuthorityReason = "All required authenticated authority sources correlate."
            }
        };
        try
        {
            passed.Validate();
            return passed;
        }
        catch (InvalidDataException)
        {
            return record;
        }
    }

    private async Task FinishAsync()
    {
        var session = _session ?? throw new InvalidOperationException("Acceptance session is missing.");
        var evidence = _evidence ?? throw new InvalidOperationException("Acceptance evidence writer is missing.");
        _config.SelectedProvider = BridgeConstants.GoogleTranslateWebProviderId;
        BridgeConfig.SaveAtomic(_paths.ConfigPath, _config);
        if (_pipe is not null && _pipe.IsConnected)
        {
            await _pipe.SendAsync("session_finalize", null, new JsonObject(), CancellationToken.None);
        }
        if (_handyPipe is not null && _handyPipe.IsConnected)
        {
            await _handyPipe.SendAsync("session_finalize", null, new JsonObject(), CancellationToken.None);
        }
        _runtime.EndSession(session.SessionId, session.Token);
        var settingsHash = CandidateFreezeDocument.HashFile(HandyEnvironment.SettingsPath);
        var result = new AcceptanceReportWriter(evidence.RootDirectory)
            .Write(session, evidence.JsonlPath, settingsHash, _readiness);
        _state.Text = result.Report.ReportStatus == "pass"
            ? "Физическая acceptance-сессия PASS. Report и ledger записаны."
            : "Acceptance-сессия завершена, но обязательные gates не все PASS.";
        _details.Text =
            $"Session: {session.SessionId:D}\r\n" +
            $"Report: {result.ReportPath}\r\n" +
            $"Report SHA-256: {result.ReportSha256}\r\n" +
            $"Ledger: {result.LedgerEntryPath}\r\n" +
            $"Records: {result.Report.RunRecordCount}\r\n" +
            $"Status: {result.Report.ReportStatus}\r\n\r\n" +
            "Мастер не выполняет uninstall/rollback из собственного процесса. Закройте его; автоматический closeout продолжит lifecycle drill и восстановит exact candidate.";
        _action.Enabled = false;
        _cancel.Text = "Закрыть мастер";
        _notification.ShowBalloonTip(6000, "Owner Acceptance завершён", result.Report.ReportStatus, ToolTipIcon.Info);
    }

    private void FailWizard(Exception exception)
    {
        _logger.Error("acceptance", "wizard_failed", exception is BridgeException bridge ? bridge.ErrorCode : "INTERNAL_ERROR",
            new Dictionary<string, object?> { ["exception"] = exception.GetType().Name });
        _state.Text = "Проверка остановлена";
        _state.ForeColor = Color.DarkRed;
        _details.Text = exception switch
        {
            FileNotFoundException =>
                "Не найден компонент расширенной проверки. Переустановите приложение из полного установочного пакета и повторите попытку.",
            BridgeException known =>
                $"{ErrorCatalog.Get(known.ErrorCode).UserMessageRu}\r\n\r\nТехнический код: {known.ErrorCode}",
            _ =>
                "Проверка не завершилась. Вернитесь на главный экран, откройте диагностику и экспортируйте безопасный пакет для поддержки."
        };
        _action.Enabled = false;
    }

    private static string BuildPreflightText(
        CandidateFreezeDocument freeze,
        HandyBaseline baseline,
        AcceptanceSessionHandle session) =>
        $"Version: {freeze.Candidate.Version}\r\n" +
        $"Git commit: {freeze.Candidate.GitCommit}\r\n" +
        $"Git tree: {freeze.Candidate.GitTree}\r\n" +
        $"Tag: {freeze.GitTag}\r\n" +
        $"Source: {freeze.Candidate.SourceSha256}\r\n" +
        $"Portable: {freeze.Candidate.PortableSha256}\r\n" +
        $"Setup: {freeze.Candidate.SetupSha256}\r\n" +
        $"Extension: {freeze.Candidate.ExtensionSha256}\r\n" +
        $"Bridge: {freeze.Candidate.BridgeSha256}\r\n" +
        $"Handy patched: {freeze.Candidate.HandySha256}\r\n" +
        $"Handy original: {freeze.OriginalHandySha256}\r\n" +
        $"Ordinary baseline/current: {freeze.OrdinaryBinding} / {baseline.TranscribeHotkey}\r\n" +
        $"Selected microphone: {(baseline.SelectedMicrophone is null ? "не определён" : "hash available")}\r\n" +
        $"Session: {session.SessionId:D}\r\n" +
        $"Expires: {session.ExpiresAtUtc:O}";

    private string BuildCaseInstructions(AcceptanceCasePlan plan)
    {
        var phrase = SyntheticAcceptancePhrases.Get(plan.PromptId);
        var marker = plan.EffectiveMarker is null ? string.Empty : $" {plan.EffectiveMarker}";
        var hotkey = plan.Mode == "ordinary"
            ? (_freeze?.OrdinaryBinding ?? "ordinary binding")
            : plan.HotkeyCandidate ?? _config.Handy.TranslatedHotkeyEffective ?? "translated binding";
        var gesture = plan.CaseId == "hotkey.long-hold"
            ? "Удерживайте сочетание примерно две секунды, затем отпустите один раз."
            : "Нажмите сочетание один раз.";
        var completion = plan.TargetApplication == "insertion_probe"
            ? plan.Mode == "translated_failure"
                ? "Дождитесь уведомления Handy. В поле проверки нажмите кнопку только после того, как станет доступна проверка отказа."
                : "После вставки нажмите кнопку объективной проверки в защищённом поле."
            : $"Сейчас автоматически откроется {TargetApplicationLabel(plan.TargetApplication)}. Не переключайте окно: вставка и late-check подтвердятся автоматически.";
        return $"Горячая клавиша: {hotkey}\r\nМаршрут: {plan.ProviderId}\r\nЦель: {TargetApplicationLabel(plan.TargetApplication)}\r\n\r\n" +
               $"Произнесите: {phrase}{marker}\r\n\r\n{gesture} {completion}";
    }

    private static string TargetApplicationLabel(string? targetApplication) => targetApplication switch
    {
        "insertion_probe" => "защищённое тестовое поле",
        "notepad" => "Блокнот Windows",
        "edge_textarea" => "локальная тестовая страница Microsoft Edge",
        "codex_composer" => "поле сообщения Codex/ChatGPT",
        "vscode_editor" => "новый редактор Visual Studio Code",
        _ => "контролируемая тестовая цель"
    };

    private string ProgressText() => _totalCases == 0
        ? $"hotkey candidate {_hotkeyIndex + 1}/{_hotkeyCandidates.Length}"
        : $"пройдено {_passedCases}/{_totalCases}";

    private static Guid? ParseGuid(string? value) => Guid.TryParse(value, out var parsed) ? parsed : null;

    private static string Sha256(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static int RequiredInt(JsonObject payload, string key) =>
        payload[key] is JsonValue value && value.TryGetValue<int>(out var parsed)
            ? parsed
            : throw new InvalidDataException($"Acceptance payload field '{key}' is invalid.");

    private static int? OptionalInt(JsonObject payload, string key) =>
        payload[key] is null
            ? null
            : payload[key] is JsonValue value && value.TryGetValue<int>(out var parsed)
                ? parsed
                : throw new InvalidDataException($"Acceptance payload field '{key}' is invalid.");

    private static string? OptionalString(JsonObject payload, string key) =>
        payload[key] is null
            ? null
            : payload[key] is JsonValue value && value.TryGetValue<string>(out var parsed)
                ? parsed
                : throw new InvalidDataException($"Acceptance payload field '{key}' is invalid.");

    private static string RequiredString(JsonObject payload, string key) =>
        payload[key] is JsonValue value && value.TryGetValue<string>(out var parsed)
            ? parsed
            : throw new InvalidDataException($"Acceptance payload field '{key}' is invalid.");

    private static bool RequiredBool(JsonObject payload, string key) =>
        payload[key] is JsonValue value && value.TryGetValue<bool>(out var parsed)
            ? parsed
            : throw new InvalidDataException($"Acceptance payload field '{key}' is invalid.");

    private static long RequiredLong(JsonObject payload, string key) =>
        payload[key] is JsonValue value && value.TryGetValue<long>(out var parsed)
            ? parsed
            : throw new InvalidDataException($"Acceptance payload field '{key}' is invalid.");

    private static long? OptionalLong(JsonObject payload, string key) =>
        payload[key] is null
            ? null
            : payload[key] is JsonValue value && value.TryGetValue<long>(out var parsed)
                ? parsed
                : throw new InvalidDataException($"Acceptance payload field '{key}' is invalid.");

    private static IReadOnlyList<AcceptanceForegroundEventRecord> RequiredForegroundTrace(JsonObject payload)
    {
        if (payload["foreground_trace"] is not JsonArray array || array.Count is < 1 or > 256)
        {
            throw new InvalidDataException("Acceptance foreground trace is missing or outside its bound.");
        }
        var result = new List<AcceptanceForegroundEventRecord>(array.Count);
        foreach (var node in array)
        {
            if (node is not JsonObject item || item.Count != 4 ||
                item.Any(pair => pair.Key is not ("monotonic_ms" or "process_hash" or "target_foreground" or "edge_process")))
            {
                throw new InvalidDataException("Acceptance foreground trace entry is invalid.");
            }
            var monotonic = RequiredLong(item, "monotonic_ms");
            if (monotonic < 0 || (result.Count > 0 && monotonic < result[^1].MonotonicMilliseconds))
            {
                throw new InvalidDataException("Acceptance foreground trace time regressed.");
            }
            result.Add(new AcceptanceForegroundEventRecord(
                monotonic,
                OptionalString(item, "process_hash"),
                RequiredBool(item, "target_foreground"),
                RequiredBool(item, "edge_process")));
        }
        return result;
    }

    private async void WizardClosing(object? sender, FormClosingEventArgs e)
    {
        _runtime.CaseUpdated -= RuntimeCaseUpdated;
        _stop.Cancel();
        _caseTimeout?.Cancel();
        if (_session is not null && _runtime.IsActive)
        {
            try
            {
                _runtime.EndSession(_session.SessionId, _session.Token);
            }
            catch (BridgeException)
            {
            }
        }
        if (_pipe is not null)
        {
            await _pipe.DisposeAsync();
            _pipe = null;
        }
        if (_handyPipe is not null)
        {
            await _handyPipe.DisposeAsync();
            _handyPipe = null;
        }
        if (_pipeReader is not null)
        {
            try
            {
                await _pipeReader;
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException)
            {
            }
        }
        if (_handyPipeReader is not null)
        {
            try
            {
                await _handyPipeReader;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException)
            {
            }
        }
        if (_probe is { HasExited: false })
        {
            _probe.Kill(entireProcessTree: false);
            await _probe.WaitForExitAsync();
        }
        _probe?.Dispose();
        if (_acceptanceHandyStarted && _baseline is not null)
        {
            try
            {
                await StopExactHandyAsync(_baseline);
                StartHandy(_baseline);
                _acceptanceHandyStarted = false;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or
                                      System.ComponentModel.Win32Exception or TimeoutException)
            {
                _logger.Error("acceptance", "handy_normal_restart_failed", "HANDY_TRANSACTION_FAILED",
                    new Dictionary<string, object?> { ["exception"] = ex.GetType().Name });
            }
        }
        _notification.Visible = false;
        _notification.Dispose();
        _stop.Dispose();
    }
}
