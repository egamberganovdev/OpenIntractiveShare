using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OpenInteractiveShare.Pc.Core;
using OpenInteractiveShare.Pc.Localization;
using OpenInteractiveShare.Pc.Services;
using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<DiscoveredMonitor> _monitors = [];
    private readonly ObservableCollection<string> _logs = [];
    private readonly DiscoveryClient _discoveryClient = new();
    private readonly DispatcherTimer _diagnosticsTimer;

    private SecureSessionClient? _session;
    private CancellationTokenSource? _connectCts;
    private Task? _connectTask;
    private ScreenCaptureLoop? _capture;
    private RemoteInputController? _input;
    private long _sessionStartedTimestamp;
    private bool _busy;
    private bool _discovering;
    private bool _disconnectInProgress;
    private bool _closing;
    private bool _allowClose;
    private bool _suppressMonitorSelection;

    public MainWindow()
    {
        InitializeComponent();

        MonitorList.ItemsSource = _monitors;
        LogList.ItemsSource = _logs;

        _diagnosticsTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _diagnosticsTimer.Tick += (_, _) => UpdateDiagnostics();

        LoadDisplays();
        LoadQualityOptions();
        LoadFpsOptions();
        UpdateControlStates();
        SetState(Strings.Get("ConnectionStateIdleBadge"), Strings.Get("ConnectionStateIdleHeadline"),
            Strings.Get("ConnectionStateIdleDetail"), "Surface2Brush");
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        AddLog(Strings.Get("LogAppStarted"));
        try
        {
            await RefreshMonitorsAsync();
        }
        catch (Exception ex)
        {
            AddLog(Strings.Format("LogDiscoveryUnexpectedError", ex.GetType().Name, ex.Message));
        }
    }

    private void LoadDisplays()
    {
        try
        {
            IReadOnlyList<DisplayInfo> displays = DisplayEnumerator.GetDisplays();
            DisplayComboBox.ItemsSource = displays;
            if (displays.Count > 0)
            {
                DisplayComboBox.SelectedIndex = 0;
                AddLog(Strings.Format("LogDisplaysDetected", displays.Count));
            }
            else
            {
                AddLog(Strings.Get("LogNoDisplays"));
            }
        }
        catch (Exception ex)
        {
            AddLog(Strings.Format("LogDisplayEnumerationError", ex.GetType().Name, ex.Message));
        }
    }

    private void LoadQualityOptions()
    {
        QualityComboBox.ItemsSource = new[]
        {
            new QualityOption(Strings.Get("QualityFast"), 960, 55, 30, 70),
            new QualityOption(Strings.Get("QualityBalanced"), 1280, 65, 40, 82),
            new QualityOption(Strings.Get("QualityHigh"), 1920, 72, 45, 88),
            new QualityOption(Strings.Get("QualityFullDisplay"), ProtocolConstants.MaxFrameDimension, 75, 50, 90)
        };
        QualityComboBox.SelectedIndex = 1;
    }

    private void LoadFpsOptions()
    {
        FpsComboBox.ItemsSource = new[]
        {
            new FpsChoice(Strings.Get("Fps30Option"), 30),
            new FpsChoice(Strings.Get("Fps60Option"), 60)
        };
        FpsComboBox.SelectedIndex = 0;
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshMonitorsAsync();
    }

    private async Task RefreshMonitorsAsync()
    {
        if (_discovering || _busy || _session is not null)
        {
            return;
        }

        _discovering = true;
        RefreshButton.IsEnabled = false;
        DiscoveryStatusText.Text = Strings.Get("DiscoverySearching");
        string previousHost = HostTextBox.Text.Trim();

        try
        {
            IReadOnlyList<DiscoveredMonitor> found =
                await _discoveryClient.DiscoverAsync(TimeSpan.FromSeconds(2.5));

            _suppressMonitorSelection = true;
            _monitors.Clear();
            foreach (DiscoveredMonitor monitor in found)
            {
                _monitors.Add(monitor);
            }
            _suppressMonitorSelection = false;

            if (found.Count == 0)
            {
                DiscoveryStatusText.Text = string.IsNullOrWhiteSpace(_discoveryClient.LastError)
                    ? Strings.Get("DiscoveryNotFound")
                    : Strings.Format("DiscoveryNotFoundWithError", _discoveryClient.LastError);
                AddLog(Strings.Get("LogDiscoveryNoMonitor"));
                return;
            }

            DiscoveryStatusText.Text = Strings.Format("DiscoveryFoundCount", found.Count);
            DiscoveredMonitor? pick =
                _monitors.FirstOrDefault(m => string.Equals(m.Host, previousHost, StringComparison.OrdinalIgnoreCase))
                ?? _monitors.FirstOrDefault(m => m.ProtocolVersion == ProtocolConstants.Version)
                ?? _monitors[0];
            MonitorList.SelectedItem = pick;

            foreach (DiscoveredMonitor monitor in found)
            {
                AddLog(Strings.Format("LogDiscoveryMonitor", monitor.Name, monitor.Endpoint, monitor.Status));
            }
        }
        catch (Exception ex)
        {
            DiscoveryStatusText.Text = Strings.Format("DiscoverySearchError", ex.Message);
            AddLog(Strings.Format("LogDiscoveryError", ex.GetType().Name, ex.Message));
        }
        finally
        {
            _suppressMonitorSelection = false;
            _discovering = false;
            UpdateControlStates();
        }
    }

    private void MonitorList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressMonitorSelection || MonitorList.SelectedItem is not DiscoveredMonitor monitor)
        {
            return;
        }

        HostTextBox.Text = monitor.Host;
        PortTextBox.Text = monitor.Port.ToString();
        AddLog(Strings.Format("LogMonitorSelected", monitor.Name, monitor.Endpoint));

        if (monitor.ProtocolVersion != ProtocolConstants.Version)
        {
            DiscoveryStatusText.Text = Strings.Get("DiscoveryProtocolMismatchHint");
        }
    }

    private void PairingCode_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(c => c is < '0' or > '9');
    }

    private void PairingCode_Pasting(object sender, System.Windows.DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(System.Windows.DataFormats.UnicodeText) ||
            e.DataObject.GetData(System.Windows.DataFormats.UnicodeText) is not string text ||
            !ProtocolValidator.IsSixDigitCode(text.Trim()))
        {
            e.CancelCommand();
            return;
        }

        PairingCodeTextBox.Text = text.Trim();
        PairingCodeTextBox.CaretIndex = PairingCodeTextBox.Text.Length;
        e.Handled = true;
    }

    private void PairingCode_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ConnectButton_Click(sender, e);
        }
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null || _closing)
        {
            return;
        }

        Task task = ConnectAsync();
        _connectTask = task;
        try
        {
            await task;
        }
        catch (Exception ex)
        {
            AddLog(Strings.Format("LogConnectTaskUnexpectedError", ex.GetType().Name, ex.Message));
        }        finally
        {
            if (ReferenceEquals(_connectTask, task))
            {
                _connectTask = null;
            }
        }
    }

    private async Task ConnectAsync()
    {
        if (!TryReadConnectionInput(
                out string host,
                out int port,
                out DisplayInfo display,
                out QualityOption quality,
                out int fps,
                out string? expectedFingerprint))
        {
            return;
        }

        SetBusy(true);
        SetState(Strings.Get("ConnectionStateConnectingBadge"), Strings.Get("ConnectionStateConnectingHeadline"),
            Strings.Format("ConnectionStateConnectingDetail", host, port), "AccentBrush");
        AddLog(Strings.Format("LogConnectStarted", host, port, display.Bounds.Width, display.Bounds.Height));

        _connectCts = new CancellationTokenSource();
        var options = new SessionOptions
        {
            Host = host,
            Port = port,
            PairingCode = PairingCodeTextBox.Text.Trim(),
            ExpectedTlsFingerprint = expectedFingerprint,
            PcName = Environment.MachineName,
            PcId = Convert.ToHexString(Guid.NewGuid().ToByteArray()),
            Width = display.Bounds.Width,
            Height = display.Bounds.Height,
            FpsCap = fps
        };

        var session = new SecureSessionClient(options);
        _session = session;
        session.InputReceived += Session_InputReceived;
        session.InputApplyFailed += Session_InputApplyFailed;
        session.Diagnostics += Session_Diagnostics;
        session.SessionEnded += Session_SessionEnded;

        try
        {
            PairResultMessage result = await session.PairAsync(_connectCts.Token);

            if (!result.Accepted)
            {
                string message = DescribeRejection(result.Reason);
                AddLog(Strings.Format("LogMonitorRejected", result.Reason ?? Strings.Get("RejectReasonUnspecified")));
                await CleanupSessionAsync();
                SetState(Strings.Get("ConnectionStateRejectedBadge"), Strings.Get("ConnectionStateRejectedHeadline"), message, "DangerBrush");
                return;
            }

            PairingCodeTextBox.Clear();
            AddLog(Strings.Format("LogMonitorApproved", result.MonitorName ?? Strings.Get("MonitorFallbackName")));
            SetState(Strings.Get("ConnectionStateApprovedBadge"), Strings.Get("ConnectionStateApprovedHeadline"),
                Strings.Get("ConnectionStateApprovedDetail"), "WarningBrush");

            // The sink maps the physical desktop rectangle of the selected display.
            _input = new RemoteInputController(new WindowsMouseSink(), display.Bounds);

            await session.StartSessionAsync(_connectCts.Token);

            _sessionStartedTimestamp = Stopwatch.GetTimestamp();
            _diagnosticsTimer.Start();
            StartCapture(session, display, quality, fps);
            ShowActiveSession(session, result.MonitorName ?? host, host, port, display);

            SetState(Strings.Get("ConnectionStateActiveBadge"), Strings.Get("ConnectionStateActiveHeadline"),
                Strings.Format("ConnectionStateActiveDetail", display.Label, result.MonitorName ?? host),
                "SuccessBrush");
            AddLog(Strings.Format("LogSessionActive", result.MonitorName ?? host));
        }
        catch (OperationCanceledException) when (_connectCts?.IsCancellationRequested == true)
        {
            AddLog(Strings.Get("LogConnectCanceled"));
            await CleanupSessionAsync();
            if (!_closing)
            {
                SetState(Strings.Get("ConnectionStateIdleBadge"), Strings.Get("ConnectionStateCanceledHeadline"),
                    Strings.Get("ConnectionStateCanceledDetail"), "Surface2Brush");
            }
        }
        catch (Exception ex)
        {
            string stage = session.LastStage;
            string detail = DescribeConnectionError(ex, session, expectedFingerprint, stage);
            AddLog(Strings.Format("LogConnectionErrorStage", stage, ex.GetType().Name, ex.Message));
            await CleanupSessionAsync();
            if (!_closing)
            {
                SetState(Strings.Get("ConnectionStateErrorBadge"), Strings.Get("ConnectionStateFailedHeadline"), detail, "DangerBrush");
            }
        }
        finally
        {
            _connectCts?.Dispose();
            _connectCts = null;
            SetBusy(false);
        }
    }

    private bool TryReadConnectionInput(
        out string host,
        out int port,
        out DisplayInfo display,
        out QualityOption quality,
        out int fps,
        out string? expectedFingerprint)
    {
        host = HostTextBox.Text.Trim();
        port = ProtocolConstants.TlsPort;
        display = DisplayComboBox.SelectedItem as DisplayInfo ?? new DisplayInfo(0, "?", new DisplayRect(0, 0, 0, 0), false);
        quality = QualityComboBox.SelectedItem as QualityOption
                  ?? new QualityOption(Strings.Get("QualityBalancedFallback"), 1280, 65, 40, 82);
        fps = (FpsComboBox.SelectedItem as FpsChoice)?.Value ?? 30;
        expectedFingerprint = null;

        if (MonitorList.SelectedItem is DiscoveredMonitor { ProtocolVersion: not ProtocolConstants.Version } incompatible &&
            string.Equals(host, incompatible.Host, StringComparison.OrdinalIgnoreCase))
        {
            SetState(Strings.Get("ConnectionStateIncompatibleBadge"), Strings.Get("ConnectionStateIncompatibleHeadline"),
                Strings.Format("ConnectionStateIncompatibleDetail", incompatible.ProtocolVersion, ProtocolConstants.Version),
                "DangerBrush");
            return false;
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            SetState(Strings.Get("ConnectionStateErrorBadge"), Strings.Get("ValidationHostMissingHeadline"),
                Strings.Get("ValidationHostMissingDetail"), "DangerBrush");
            return false;
        }

        if (!IPAddress.TryParse(host, out _) && Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            SetState(Strings.Get("ConnectionStateErrorBadge"), Strings.Get("ValidationHostInvalidHeadline"),
                Strings.Get("ValidationHostInvalidDetail"), "DangerBrush");
            return false;
        }

        if (!int.TryParse(PortTextBox.Text.Trim(), out port) || port is < 1 or > 65535)
        {
            SetState(Strings.Get("ConnectionStateErrorBadge"), Strings.Get("ValidationPortInvalidHeadline"),
                Strings.Get("ValidationPortInvalidDetail"), "DangerBrush");
            return false;
        }

        string code = PairingCodeTextBox.Text.Trim();
        if (!ProtocolValidator.IsSixDigitCode(code))
        {
            SetState(Strings.Get("ConnectionStateErrorBadge"), Strings.Get("ValidationCodeIncompleteHeadline"),
                Strings.Get("ValidationCodeIncompleteDetail"), "DangerBrush");
            PairingCodeTextBox.Focus();
            return false;
        }

        if (DisplayComboBox.SelectedItem is not DisplayInfo || !display.Bounds.IsValid)
        {
            SetState(Strings.Get("ConnectionStateErrorBadge"), Strings.Get("ValidationDisplayMissingHeadline"),
                Strings.Get("ValidationDisplayMissingDetail"), "DangerBrush");
            return false;
        }

        DiscoveredMonitor? discovered = null;
        foreach (DiscoveredMonitor candidate in _monitors)
        {
            if (candidate.Port == port &&
                string.Equals(candidate.Host, host, StringComparison.OrdinalIgnoreCase))
            {
                discovered = candidate;
                break;
            }
        }

        if (discovered?.TlsFingerprint is { Length: > 0 } fingerprint)
        {
            expectedFingerprint = fingerprint;
        }

        return true;
    }

    private void StartCapture(
        SecureSessionClient session,
        DisplayInfo display,
        QualityOption quality,
        int fps)
    {
        var capture = new ScreenCaptureLoop(display, quality, fps, session.TryQueueFrame);
        capture.Failed += Capture_Failed;
        _capture = capture;
        capture.Start();
        AddLog(Strings.Format("LogCaptureStarted", display.DeviceName, quality.MaxDimension, fps));
    }

    private void Capture_Failed(Exception exception)
    {
        if (_closing)
        {
            return;
        }

        _ = Dispatcher.InvokeAsync(async () =>
        {
            if (_closing || _session is null)
            {
                return;
            }

            AddLog(Strings.Format("LogCaptureError", exception.GetType().Name, exception.Message));
            await RequestDisconnectAsync("capture_error");
            if (!_closing)
            {
                SetState(Strings.Get("ConnectionStateErrorBadge"), Strings.Get("ConnectionStateCaptureFailedHeadline"),
                    Strings.Get("ConnectionStateCaptureFailedDetail"),
                    "DangerBrush");
            }
        });
    }

    private void Session_InputReceived(InputMessage message)
    {
        // A sensor action must never end the screen-sharing session. If Windows
        // refuses this single injection, the failure is logged, every held mouse
        // button is released (so no button can stay stuck) and the session keeps
        // running: the next touch simply tries again.
        _input?.Handle(message);
    }

    private void Session_InputApplyFailed(InputMessage message, Exception exception)
    {
        // Runs on the reader thread; the mouse sink is thread-safe and the UI
        // fields are updated through the dispatcher.
        try
        {
            _input?.ReleaseAll();
        }
        catch (Exception releaseError)
        {
            AddLog(Strings.Format("LogReleaseButtonsError", releaseError.Message));
        }

        AddLog(Strings.Format("LogInputApplyFailed", DescribeAction(message.Action),
            exception.GetType().Name, exception.Message));

        AddLog(Strings.Get("LogSessionContinues"));

        string text = Strings.Format("InputIssueLastActionFailed", exception.Message);
        if (Dispatcher.CheckAccess())
        {
            ShowInputIssue(text);
        }
        else
        {
            _ = Dispatcher.BeginInvoke(() => ShowInputIssue(text));
        }
    }

    private void ShowInputIssue(string text)
    {
        if (_closing)
        {
            return;
        }

        InputIssueText.Text = text;
        InputIssueText.Visibility = Visibility.Visible;
    }

    private static string DescribeAction(string action) => action switch
    {
        "click" => Strings.Get("InputActionClick"),
        "down" => Strings.Get("InputActionDown"),
        "move" => Strings.Get("InputActionMove"),
        "up" => Strings.Get("InputActionUp"),
        "rightclick" => Strings.Get("InputActionRightClick"),
        "scroll" => Strings.Get("InputActionScroll"),
        "cancel" => Strings.Get("InputActionCancel"),
        _ => action
    };

    private void Session_Diagnostics(string message)
    {
        // Raised from the network threads; AddLog marshals to the UI thread.
        AddLog(message);
    }

    private void Session_SessionEnded(SessionEndedEventArgs args)
    {
        if (_closing)
        {
            return;
        }

        _ = Dispatcher.InvokeAsync(async () => await HandleSessionEndedAsync(args));
    }

    private async Task HandleSessionEndedAsync(SessionEndedEventArgs args)
    {
        if (_session is null)
        {
            return;
        }

        // The transport reports a structured reason; the wording lives in the
        // localization resources.
        string message = DescribeSessionEnd(args);
        AddLog(args.Exception is null
            ? Strings.Format("LogSessionEnded", message)
            : Strings.Format(
                "LogSessionEndedWithException",
                message,
                args.Exception.GetType().Name,
                args.Exception.Message));

        // Machine-readable context (frame counters, gaps, protocol detail) so a
        // remote report contains everything needed to classify the failure.
        if (!string.IsNullOrWhiteSpace(args.Detail) &&
            !message.Contains(args.Detail, StringComparison.Ordinal))
        {
            AddLog(Strings.Format("LogSessionEndDetail", args.Detail));
        }
        await CleanupSessionAsync();

        if (_closing)
        {
            return;
        }

        if (_disconnectInProgress)
        {
            return;
        }

        SetState(args.IsError ? Strings.Get("ConnectionStateErrorBadge") : Strings.Get("ConnectionStateEndedBadge"),
            args.IsError ? Strings.Get("ConnectionStateEndedErrorHeadline") : Strings.Get("ConnectionStateEndedHeadline"),
            message,
            args.IsError ? "DangerBrush" : "Surface2Brush");
    }

    private static string DescribeSessionEnd(SessionEndedEventArgs args) => args.Reason switch
    {
        SessionEndReason.UserDisconnect => Strings.Get("SessionEndUserDisconnect"),
        SessionEndReason.PeerClosed => Strings.Get("SessionEndPeerClosed"),
        SessionEndReason.PeerDisconnect => Strings.Get("SessionEndPeerDisconnect"),
        SessionEndReason.PeerSessionEnded => Strings.Get("SessionEndPeerSessionEnded"),
        SessionEndReason.PeerError => Strings.Format(
            "SessionEndPeerError",
            args.Detail ?? Strings.Get("RejectReasonUnknown")),
        SessionEndReason.PeerTimeout => Strings.Get("SessionEndPeerTimeout"),
        SessionEndReason.ProtocolError => Strings.Format(
            "SessionEndProtocolError",
            args.Detail ?? Strings.Get("RejectReasonUnknown")),
        SessionEndReason.TransportError => Strings.Get("SessionEndTransportError"),
        SessionEndReason.VideoSendFailed => Strings.Get("SessionEndVideoSendFailed"),
        SessionEndReason.HeartbeatError => Strings.Get("SessionEndHeartbeatError"),
        _ => Strings.Format("SessionEndUnknown", args.DiagnosticCode)
    };

    private async void DisconnectButton_Click(object sender, RoutedEventArgs e)
    {
        await RequestDisconnectAsync("user");
    }

    private async Task RequestDisconnectAsync(string reason)
    {
        if (_disconnectInProgress || _closing)
        {
            return;
        }

        _disconnectInProgress = true;
        try
        {
            SetState(Strings.Get("ConnectionStateDisconnectingBadge"), Strings.Get("ConnectionStateDisconnectingHeadline"),
                Strings.Get("ConnectionStateDisconnectingDetail"), "WarningBrush");

            _connectCts?.Cancel();
            Task? connectTask = _connectTask;
            if (connectTask is not null)
            {
                try
                {
                    await connectTask;
                }
                catch
                {
                    // ConnectAsync reports its own errors.
                }
            }

            SecureSessionClient? session = _session;
            if (session is not null)
            {
                StopCapture();
                ReleaseInput();
                try
                {
                    await session.DisconnectAsync(reason);
                }
                catch (Exception ex)
                {
                    AddLog(Strings.Format("LogDisconnectError", ex.GetType().Name, ex.Message));
                }
            }

            await CleanupSessionAsync();
            if (!_closing)
            {
                SetState(Strings.Get("ConnectionStateIdleBadge"), Strings.Get("ConnectionStateDisconnectedHeadline"),
                    Strings.Get("ConnectionStateDisconnectedDetail"), "Surface2Brush");
            }
        }
        finally
        {
            _disconnectInProgress = false;
            UpdateControlStates();
        }
    }

    private async Task CleanupSessionAsync()
    {
        StopCapture();
        ReleaseInput();
        _diagnosticsTimer.Stop();

        SecureSessionClient? session = _session;
        _session = null;
        SharingBanner.Visibility = Visibility.Collapsed;

        if (session is not null)
        {
            session.InputReceived -= Session_InputReceived;
            session.InputApplyFailed -= Session_InputApplyFailed;
            session.Diagnostics -= Session_Diagnostics;
            session.SessionEnded -= Session_SessionEnded;
            try
            {
                await session.DisposeAsync();
            }
            catch (Exception ex)
            {
                AddLog(Strings.Format("LogSessionCloseError", ex.GetType().Name, ex.Message));
            }
        }
        UpdateControlStates();
    }

    private void StopCapture()
    {
        ScreenCaptureLoop? capture = _capture;
        _capture = null;
        if (capture is null)
        {
            return;
        }

        capture.Failed -= Capture_Failed;
        if (capture.OutputWidth > 0)
        {
            AddLog(Strings.Format("LogCaptureStopped", capture.OutputWidth, capture.OutputHeight));
        }
        capture.Dispose();
    }

    private void ReleaseInput()
    {
        try
        {
            _input?.ReleaseAll();
        }
        catch (Exception ex)
        {
            AddLog(Strings.Format("LogReleaseButtonsError", ex.Message));
        }
        finally
        {
            _input = null;
        }
    }

    private void ShowActiveSession(
        SecureSessionClient session,
        string monitorName,
        string host,
        int port,
        DisplayInfo display)
    {
        SharingBanner.Visibility = Visibility.Visible;
        SharingBannerText.Text = Strings.Format("SharingBannerFormat",
            monitorName, host, port, display.Bounds.Width, display.Bounds.Height);

        MonitorValueText.Text = Strings.Format("MonitorValueFormat", monitorName, host, port);
        TlsValueText.Text = Strings.Format("TlsValueFormat",
            session.TlsProtocol ?? "TLS",
            session.CipherSuite ?? Strings.Get("PlaceholderDash"));
        CertificateValueText.Text = FormatFingerprint(session.CertificateFingerprint);
        SessionIdValueText.Text = string.IsNullOrEmpty(session.SessionId)
            ? Strings.Get("PlaceholderDash")
            : session.SessionId;
        FpsValueText.Text = "0";
        LatencyValueText.Text = Strings.Get("PlaceholderDash");
        QualityValueText.Text = Strings.Get("PlaceholderDash");
        SizeValueText.Text = Strings.Get("PlaceholderDash");
        FramesValueText.Text = Strings.Get("FramesInitialValue");
        UptimeValueText.Text = Strings.Get("UptimeInitialValue");
        ErrorsValueText.Text = Strings.Get("ErrorsInitialValue");
        QueueValueText.Text = "0";
        InputValueText.Text = Strings.Get("InputInitialValue");
        InputIssueText.Visibility = Visibility.Collapsed;
        InputIssueText.Text = string.Empty;
    }

    private void UpdateDiagnostics()
    {
        SecureSessionClient? session = _session;
        ScreenCaptureLoop? capture = _capture;
        if (session is null || capture is null)
        {
            return;
        }

        FpsValueText.Text = capture.MeasuredFps.ToString();
        LatencyValueText.Text = session.LastRoundTripMs >= 0 ? session.LastRoundTripMs.ToString() : Strings.Get("PlaceholderDash");
        QualityValueText.Text = session.LastFrameQuality > 0 ? session.LastFrameQuality.ToString() : Strings.Get("PlaceholderDash");
        SizeValueText.Text = capture.OutputWidth > 0
            ? Strings.Format("FrameSizeValueFormat", capture.OutputWidth, capture.OutputHeight)
            : Strings.Get("PlaceholderDash");
        FramesValueText.Text = Strings.Format("FramesValueFormat",
            session.FramesSent, session.DroppedFrames, session.BytesSent / 1024.0 / 1024.0);
        ErrorsValueText.Text = Strings.Format("ErrorsValueFormat",
            session.ProtocolErrors, session.RejectedInputs, session.RateLimitedInputs);
        QueueValueText.Text = session.QueuedFrames.ToString();
        InputValueText.Text = Strings.Format("InputValueFormat",
            session.InputApplyFailures, session.LastInputApplyMicroseconds / 1000.0);

        if (_sessionStartedTimestamp > 0)
        {
            TimeSpan elapsed = Stopwatch.GetElapsedTime(_sessionStartedTimestamp);
            UptimeValueText.Text = elapsed.TotalHours >= 1
                ? elapsed.ToString(@"hh\:mm\:ss")
                : elapsed.ToString(@"mm\:ss");
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ConnectButton.Content = busy ? Strings.Get("ConnectButtonBusy") : Strings.Get("ConnectButton");
        UpdateControlStates();
    }

    private void UpdateControlStates()
    {
        bool hasSession = _session is not null;
        bool editable = !_busy && !hasSession;

        ConnectButton.IsEnabled = editable;
        DisconnectButton.IsEnabled = hasSession || _busy;
        RefreshButton.IsEnabled = editable && !_discovering;
        HostTextBox.IsEnabled = editable;
        PortTextBox.IsEnabled = editable;
        PairingCodeTextBox.IsEnabled = editable;
        DisplayComboBox.IsEnabled = editable;
        QualityComboBox.IsEnabled = editable;
        FpsComboBox.IsEnabled = editable;
    }

    private void SetState(string badge, string headline, string detail, string brushKey)
    {
        StateText.Text = badge;
        HeadlineText.Text = headline;
        DetailText.Text = detail;

        if (System.Windows.Application.Current.TryFindResource(brushKey) is System.Windows.Media.Brush brush)
        {
            StateBadge.Background = brush;
        }
    }

    private void AddLog(string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => AddLog(message));
            return;
        }

        _logs.Insert(0, $"{DateTime.Now:HH:mm:ss}  {message}");
        while (_logs.Count > 250)
        {
            _logs.RemoveAt(_logs.Count - 1);
        }
    }

    private static string DescribeRejection(string? reason) => reason switch
    {
        "invalid_code" => Strings.Get("RejectInvalidCode"),
        "expired_code" => Strings.Get("RejectExpiredCode"),
        "too_many_attempts" => Strings.Get("RejectTooManyAttempts"),
        "approval_timeout" => Strings.Get("RejectApprovalTimeout"),
        "rejected" => Strings.Get("RejectUserRejected"),
        "busy" => Strings.Get("RejectBusy"),
        "protocol_mismatch" => Strings.Get("RejectProtocolMismatch"),
        "invalid_request" => Strings.Get("RejectInvalidRequest"),
        _ => Strings.Format("RejectUnknownReason", reason ?? Strings.Get("RejectReasonUnknown"))
    };

    private static string DescribeConnectionError(
        Exception exception,
        SecureSessionClient session,
        string? expectedFingerprint,
        string stage)
    {
        if (!string.IsNullOrWhiteSpace(expectedFingerprint) &&
            session.CertificateFingerprint is { } presented &&
            !FingerprintsMatch(expectedFingerprint, presented))
        {
            return Strings.Get("ErrorFingerprintMismatch");
        }

        if (exception is AuthenticationException ||
            exception.InnerException is AuthenticationException)
        {
            return Strings.Get("ErrorTlsHandshake");
        }

        // A cancelled stage means "this step took longer than allowed", so it is
        // reported as a timeout of that step instead of a bare
        // "A task was canceled.".
        if (exception is OperationCanceledException || exception is TimeoutException)
        {
            return stage switch
            {
                "connect" => Strings.Get("ErrorConnectTimeout"),
                "tls" => Strings.Get("ErrorTlsTimeout"),
                "pairing" => Strings.Get("ErrorPairingTimeout"),
                "awaiting_approval" => Strings.Get("ErrorApprovalTimeout"),
                "starting" => Strings.Get("ErrorSessionStartTimeout"),
                _ => Strings.Get("ErrorMonitorTimeout")
            };
        }

        if (exception is SocketException ||
            exception.InnerException is SocketException)
        {
            return Strings.Format("ErrorTcpConnectStage", stage);
        }

        if (exception is ProtocolException)
        {
            return Strings.Format("ErrorProtocol", exception.Message);
        }

        if (exception is IOException || exception.InnerException is IOException)
        {
            return Strings.Format(
                "ErrorNetworkLostStage",
                stage,
                exception.InnerException?.Message ?? exception.Message);
        }

        return Strings.Format("ErrorUnknownStage", stage, exception.Message);
    }

    private static string FormatFingerprint(string? fingerprint)
    {        if (string.IsNullOrWhiteSpace(fingerprint))
        {
            return Strings.Get("PlaceholderDash");
        }

        string normalized = fingerprint.Replace(":", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        return string.Join(" ", Enumerable.Range(0, normalized.Length / 2)
            .Select(i => normalized.Substring(i * 2, 2)));
    }

    private static bool FingerprintsMatch(string expected, string presented) =>
        string.Equals(
            expected.Replace(":", string.Empty, StringComparison.Ordinal)
                .Replace(" ", string.Empty, StringComparison.Ordinal)
                .Trim(),
            presented,
            StringComparison.OrdinalIgnoreCase);

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        if (_closing)
        {
            return;
        }

        _closing = true;
        _connectCts?.Cancel();

        try
        {
            Task? connectTask = _connectTask;
            if (connectTask is not null)
            {
                await Task.WhenAny(connectTask, Task.Delay(TimeSpan.FromSeconds(2)));
            }

            StopCapture();
            ReleaseInput();

            SecureSessionClient? session = _session;
            if (session is not null)
            {
                try
                {
                    await session.DisconnectAsync("app_close").WaitAsync(TimeSpan.FromSeconds(1.5));
                }
                catch
                {
                    // Closing is best effort.
                }
            }

            await CleanupSessionAsync();
        }
        finally
        {
            _allowClose = true;
            Close();
        }
    }

    private sealed record FpsChoice(string Label, int Value)
    {
        public override string ToString() => Label;
    }
}
