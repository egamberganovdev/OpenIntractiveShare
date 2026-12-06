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
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenInteractiveShare.Pc.Core;
using OpenInteractiveShare.Pc.Localization;
using OpenInteractiveShare.Pc.Services;
using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc;

public partial class MainWindow : Window
{
    private enum SourceFilterMode
    {
        All,
        DisplaysOnly,
        WindowsOnly
    }

    private readonly ObservableCollection<DiscoveredMonitor> _monitors = [];
    private readonly ObservableCollection<CaptureSourceOption> _visibleSources = [];
    private readonly DiscoveryClient _discoveryClient = new();
    private readonly DispatcherTimer _diagnosticsTimer;

    private IReadOnlyList<CaptureSourceOption> _allSources = [];
    private SourceFilterMode _filterMode = SourceFilterMode.All;
    private bool _pickerSwitchingLive;

    private SecureSessionClient? _session;
    private CancellationTokenSource? _connectCts;
    private Task? _connectTask;
    private ScreenCaptureLoop? _capture;
    private RemoteInputController? _input;
    private CaptureSourceOption? _activeSource;
    private string _activeMonitorName = string.Empty;
    private long _sessionStartedTimestamp;
    private int _previewDecoding;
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
        SourceListBox.ItemsSource = _visibleSources;

        _diagnosticsTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _diagnosticsTimer.Tick += (_, _) => UpdateDiagnostics();

        LoadQualityOptions();
        LoadFpsOptions();
        UpdateControlStates();
        SetState(
            Strings.Get("ConnectionStateIdleBadge"),
            Strings.Get("ConnectionStateIdleHeadline"),
            Strings.Get("ConnectionStateIdleDetail"),
            "Surface2Brush");
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await RefreshMonitorsAsync();
        }
        catch
        {
            // Status text handles discovery failure gracefully.
        }
    }

    private void LoadQualityOptions()
    {
        QualityComboBox.ItemsSource = new[]
        {
            new QualityOption(Strings.Get("QualityFast"), 1440, 82, 68, 90),
            new QualityOption(Strings.Get("QualityBalanced"), 1920, 88, 78, 95),
            new QualityOption(Strings.Get("QualityHigh"), 2560, 92, 82, 97),
            new QualityOption(Strings.Get("QualityFullDisplay"), ProtocolConstants.MaxFrameDimension, 94, 86, 98)
        };
        QualityComboBox.SelectedIndex = 2; // Default: Sharp 2560 px QHD / Full HD native
    }

    private void LoadFpsOptions()
    {
        FpsComboBox.ItemsSource = new[]
        {
            new FpsChoice(Strings.Get("Fps30Option"), 30),
            new FpsChoice(Strings.Get("Fps60Option"), 60)
        };
        FpsComboBox.SelectedIndex = 1; // Default: Smooth 60 FPS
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
                return;
            }

            DiscoveryStatusText.Text = Strings.Format("DiscoveryFoundCount", found.Count);
            DiscoveredMonitor? pick =
                _monitors.FirstOrDefault(m => string.Equals(m.Host, previousHost, StringComparison.OrdinalIgnoreCase))
                ?? _monitors.FirstOrDefault(m => m.ProtocolVersion == ProtocolConstants.Version)
                ?? _monitors[0];
            MonitorList.SelectedItem = pick;
        }
        catch (Exception ex)
        {
            DiscoveryStatusText.Text = Strings.Format("DiscoverySearchError", ex.Message);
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

    private void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is not null || _closing)
        {
            return;
        }

        if (!TryValidateConnectionTarget(out _, out _, out _))
        {
            return;
        }

        OpenSourcePicker(switchingLive: false);
    }

    private void SwitchSourceButton_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || _capture is null || _closing)
        {
            return;
        }

        OpenSourcePicker(switchingLive: true);
    }

    private void OpenSourcePicker(bool switchingLive)
    {
        _pickerSwitchingLive = switchingLive;
        PickerQualityBar.Visibility = switchingLive ? Visibility.Collapsed : Visibility.Visible;
        PickerConfirmButton.Content = switchingLive
            ? Strings.Get("PickerApplySwitch")
            : Strings.Get("PickerStartShare");
        _filterMode = SourceFilterMode.All;
        ReloadCaptureSources();
        SourcePickerOverlay.Visibility = Visibility.Visible;
    }

    private void ReloadCaptureSources()
    {
        string? previousId = (SourceListBox.SelectedItem as CaptureSourceOption)?.Id ?? _activeSource?.Id;
        _allSources = WindowEnumerator.GetAllSources();
        ApplySourceFilter(previousId);
    }

    private void ApplySourceFilter(string? preferredId = null)
    {
        _visibleSources.Clear();
        IEnumerable<CaptureSourceOption> filtered = _filterMode switch
        {
            SourceFilterMode.DisplaysOnly => _allSources.Where(s => s.Kind == CaptureSourceKind.Display),
            SourceFilterMode.WindowsOnly => _allSources.Where(s => s.Kind != CaptureSourceKind.Display),
            _ => _allSources
        };

        foreach (CaptureSourceOption item in filtered)
        {
            _visibleSources.Add(item);
        }

        UpdateFilterButtonVisuals();
        EmptySourcesText.Visibility = _visibleSources.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        CaptureSourceOption? selected =
            (preferredId is not null ? _visibleSources.FirstOrDefault(s => s.Id == preferredId) : null)
            ?? _visibleSources.FirstOrDefault();
        SourceListBox.SelectedItem = selected;
        PickerConfirmButton.IsEnabled = selected is not null;
    }

    private void UpdateFilterButtonVisuals()
    {
        SetFilterHighlight(FilterAllButton, _filterMode == SourceFilterMode.All);
        SetFilterHighlight(FilterDisplaysButton, _filterMode == SourceFilterMode.DisplaysOnly);
        SetFilterHighlight(FilterWindowsButton, _filterMode == SourceFilterMode.WindowsOnly);
    }

    private void SetFilterHighlight(System.Windows.Controls.Button button, bool active)
    {
        string bgKey = active ? "PrimaryGradientBrush" : "";
        string fgKey = active ? "TextBrush" : "MutedBrush";

        if (!string.IsNullOrEmpty(bgKey) &&
            System.Windows.Application.Current.TryFindResource(bgKey) is System.Windows.Media.Brush activeBg)
        {
            button.Background = activeBg;
        }
        else
        {
            button.Background = System.Windows.Media.Brushes.Transparent;
        }

        if (System.Windows.Application.Current.TryFindResource(fgKey) is System.Windows.Media.Brush fg)
        {
            button.Foreground = fg;
        }
    }

    private void FilterAllButton_Click(object sender, RoutedEventArgs e)
    {
        _filterMode = SourceFilterMode.All;
        ApplySourceFilter();
    }

    private void FilterDisplaysButton_Click(object sender, RoutedEventArgs e)
    {
        _filterMode = SourceFilterMode.DisplaysOnly;
        ApplySourceFilter();
    }

    private void FilterWindowsButton_Click(object sender, RoutedEventArgs e)
    {
        _filterMode = SourceFilterMode.WindowsOnly;
        ApplySourceFilter();
    }

    private void RefreshSourcesButton_Click(object sender, RoutedEventArgs e)
    {
        ReloadCaptureSources();
    }

    private void SourceListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        PickerConfirmButton.IsEnabled = SourceListBox.SelectedItem is CaptureSourceOption;
    }

    private async void SourceListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SourceListBox.SelectedItem is CaptureSourceOption)
        {
            await ConfirmSourceSelectionAsync();
        }
    }

    private void PickerCancelButton_Click(object sender, RoutedEventArgs e)
    {
        SourcePickerOverlay.Visibility = Visibility.Collapsed;
    }

    private async void PickerConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        await ConfirmSourceSelectionAsync();
    }

    private async Task ConfirmSourceSelectionAsync()
    {
        if (SourceListBox.SelectedItem is not CaptureSourceOption chosen)
        {
            return;
        }

        SourcePickerOverlay.Visibility = Visibility.Collapsed;

        if (_pickerSwitchingLive)
        {
            if (_capture is not null)
            {
                _activeSource = chosen;
                DisplayRect liveBounds = chosen.GetLiveBounds();
                if (liveBounds.IsValid)
                {
                    _input?.UpdateBounds(liveBounds);
                }
                _capture.UpdateTarget(chosen);
                UpdateActiveShareHeader();
            }
            return;
        }

        await StartConnectionWithSourceAsync(chosen);
    }

    private async Task StartConnectionWithSourceAsync(CaptureSourceOption chosen)
    {
        if (_busy || _session is not null || _closing)
        {
            return;
        }

        Task task = ConnectAsync(chosen);
        _connectTask = task;
        try
        {
            await task;
        }
        catch (Exception ex)
        {
            SetState(
                Strings.Get("ConnectionStateErrorBadge"),
                Strings.Get("ConnectionStateFailedHeadline"),
                ex.Message,
                "DangerBrush");
        }
        finally
        {
            if (ReferenceEquals(_connectTask, task))
            {
                _connectTask = null;
            }
        }
    }

    private async Task ConnectAsync(CaptureSourceOption source)
    {
        if (!TryValidateConnectionTarget(out string host, out int port, out string? expectedFingerprint))
        {
            return;
        }

        DisplayRect sourceBounds = source.GetLiveBounds();
        if (!sourceBounds.IsValid)
        {
            SetState(
                Strings.Get("ConnectionStateErrorBadge"),
                Strings.Get("ValidationDisplayMissingHeadline"),
                Strings.Get("ValidationDisplayMissingDetail"),
                "DangerBrush");
            return;
        }

        QualityOption quality = QualityComboBox.SelectedItem as QualityOption
                                ?? new QualityOption(Strings.Get("QualityBalancedFallback"), 2560, 92, 82, 97);
        int fps = (FpsComboBox.SelectedItem as FpsChoice)?.Value ?? 60;

        SetBusy(true);
        SetState(
            Strings.Get("ConnectionStateConnectingBadge"),
            Strings.Get("ConnectionStateConnectingHeadline"),
            Strings.Format("ConnectionStateConnectingDetail", host, port),
            "AccentBrush");

        _connectCts = new CancellationTokenSource();
        var options = new SessionOptions
        {
            Host = host,
            Port = port,
            PairingCode = PairingCodeTextBox.Text.Trim(),
            ExpectedTlsFingerprint = expectedFingerprint,
            PcName = Environment.MachineName,
            PcId = Convert.ToHexString(Guid.NewGuid().ToByteArray()),
            Width = sourceBounds.Width,
            Height = sourceBounds.Height,
            FpsCap = fps
        };

        var session = new SecureSessionClient(options);
        _session = session;
        session.InputReceived += Session_InputReceived;
        session.InputApplyFailed += Session_InputApplyFailed;
        session.SessionEnded += Session_SessionEnded;

        try
        {
            PairResultMessage result = await session.PairAsync(_connectCts.Token);

            if (!result.Accepted)
            {
                string message = DescribeRejection(result.Reason);
                await CleanupSessionAsync();
                SetState(
                    Strings.Get("ConnectionStateRejectedBadge"),
                    Strings.Get("ConnectionStateRejectedHeadline"),
                    message,
                    "DangerBrush");
                return;
            }

            PairingCodeTextBox.Clear();
            SetState(
                Strings.Get("ConnectionStateApprovedBadge"),
                Strings.Get("ConnectionStateApprovedHeadline"),
                Strings.Get("ConnectionStateApprovedDetail"),
                "WarningBrush");

            _activeSource = source;
            _activeMonitorName = result.MonitorName ?? host;
            _input = new RemoteInputController(new WindowsMouseSink(), sourceBounds);

            await session.StartSessionAsync(_connectCts.Token);

            _sessionStartedTimestamp = Stopwatch.GetTimestamp();
            _diagnosticsTimer.Start();
            StartCapture(session, source, quality, fps);
            ShowActiveShareView();

            SetState(
                Strings.Get("ConnectionStateActiveBadge"),
                Strings.Get("ConnectionStateActiveHeadline"),
                Strings.Format("ConnectionStateActiveDetail", source.Title, _activeMonitorName),
                "SuccessBrush");
        }
        catch (OperationCanceledException) when (_connectCts?.IsCancellationRequested == true)
        {
            await CleanupSessionAsync();
            if (!_closing)
            {
                SetState(
                    Strings.Get("ConnectionStateIdleBadge"),
                    Strings.Get("ConnectionStateCanceledHeadline"),
                    Strings.Get("ConnectionStateCanceledDetail"),
                    "Surface2Brush");
            }
        }
        catch (Exception ex)
        {
            string stage = session.LastStage;
            string detail = DescribeConnectionError(ex, session, expectedFingerprint, stage);
            await CleanupSessionAsync();
            if (!_closing)
            {
                SetState(
                    Strings.Get("ConnectionStateErrorBadge"),
                    Strings.Get("ConnectionStateFailedHeadline"),
                    detail,
                    "DangerBrush");
            }
        }
        finally
        {
            _connectCts?.Dispose();
            _connectCts = null;
            SetBusy(false);
        }
    }

    private bool TryValidateConnectionTarget(
        out string host,
        out int port,
        out string? expectedFingerprint)
    {
        host = HostTextBox.Text.Trim();
        port = ProtocolConstants.TlsPort;
        expectedFingerprint = null;

        if (MonitorList.SelectedItem is DiscoveredMonitor { ProtocolVersion: not ProtocolConstants.Version } incompatible &&
            string.Equals(host, incompatible.Host, StringComparison.OrdinalIgnoreCase))
        {
            SetState(
                Strings.Get("ConnectionStateIncompatibleBadge"),
                Strings.Get("ConnectionStateIncompatibleHeadline"),
                Strings.Format("ConnectionStateIncompatibleDetail", incompatible.ProtocolVersion, ProtocolConstants.Version),
                "DangerBrush");
            return false;
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            SetState(
                Strings.Get("ConnectionStateErrorBadge"),
                Strings.Get("ValidationHostMissingHeadline"),
                Strings.Get("ValidationHostMissingDetail"),
                "DangerBrush");
            return false;
        }

        if (!IPAddress.TryParse(host, out _) && Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            SetState(
                Strings.Get("ConnectionStateErrorBadge"),
                Strings.Get("ValidationHostInvalidHeadline"),
                Strings.Get("ValidationHostInvalidDetail"),
                "DangerBrush");
            return false;
        }

        if (!int.TryParse(PortTextBox.Text.Trim(), out port) || port is < 1 or > 65535)
        {
            SetState(
                Strings.Get("ConnectionStateErrorBadge"),
                Strings.Get("ValidationPortInvalidHeadline"),
                Strings.Get("ValidationPortInvalidDetail"),
                "DangerBrush");
            return false;
        }

        string code = PairingCodeTextBox.Text.Trim();
        if (!ProtocolValidator.IsSixDigitCode(code))
        {
            SetState(
                Strings.Get("ConnectionStateErrorBadge"),
                Strings.Get("ValidationCodeIncompleteHeadline"),
                Strings.Get("ValidationCodeIncompleteDetail"),
                "DangerBrush");
            PairingCodeTextBox.Focus();
            return false;
        }

        DiscoveredMonitor? discovered = _monitors.FirstOrDefault(candidate =>
            candidate.Port == port &&
            string.Equals(candidate.Host, host, StringComparison.OrdinalIgnoreCase));

        if (discovered?.TlsFingerprint is { Length: > 0 } fingerprint)
        {
            expectedFingerprint = fingerprint;
        }

        return true;
    }

    private void StartCapture(
        SecureSessionClient session,
        CaptureSourceOption source,
        QualityOption quality,
        int fps)
    {
        var capture = new ScreenCaptureLoop(
            source,
            quality,
            fps,
            session.TryQueueFrame,
            () => session.QueuedFrames,
            () => session.LastEncodeAndQueueMs);
        capture.Failed += Capture_Failed;
        capture.BoundsChanged += Capture_BoundsChanged;
        capture.PreviewFrameReady += Capture_PreviewFrameReady;
        _capture = capture;
        capture.Start();
    }

    private void Capture_BoundsChanged(DisplayRect liveBounds)
    {
        if (liveBounds.IsValid)
        {
            _input?.UpdateBounds(liveBounds);
        }
    }

    private void Capture_PreviewFrameReady(byte[] jpegBytes)
    {
        if (_closing || _session is null)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _previewDecoding, 1, 0) != 0)
        {
            return;
        }

        try
        {
            using var ms = new MemoryStream(jpegBytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 960;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();

            _ = Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                try
                {
                    if (!_closing && _session is not null)
                    {
                        LivePreviewImage.Source = bmp;
                        PreviewPlaceholderText.Visibility = Visibility.Collapsed;
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _previewDecoding, 0);
                }
            });
        }
        catch
        {
            Interlocked.Exchange(ref _previewDecoding, 0);
        }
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

            await RequestDisconnectAsync("capture_error");
            if (!_closing)
            {
                SetState(
                    Strings.Get("ConnectionStateErrorBadge"),
                    Strings.Get("ConnectionStateCaptureFailedHeadline"),
                    Strings.Get("ConnectionStateCaptureFailedDetail"),
                    "DangerBrush");
            }
        });
    }

    private void Session_InputReceived(InputMessage message)
    {
        _input?.Handle(message);
    }

    private void Session_InputApplyFailed(InputMessage message, Exception exception)
    {
        try
        {
            _input?.ReleaseAll();
        }
        catch
        {
            // Best-effort release only.
        }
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

        string message = DescribeSessionEnd(args);
        await CleanupSessionAsync();

        if (_closing || _disconnectInProgress)
        {
            return;
        }

        SetState(
            args.IsError ? Strings.Get("ConnectionStateErrorBadge") : Strings.Get("ConnectionStateEndedBadge"),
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
            SetState(
                Strings.Get("ConnectionStateDisconnectingBadge"),
                Strings.Get("ConnectionStateDisconnectingHeadline"),
                Strings.Get("ConnectionStateDisconnectingDetail"),
                "WarningBrush");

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
                    // Handled by ConnectAsync.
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
                catch
                {
                    // Best-effort disconnect.
                }
            }

            await CleanupSessionAsync();
            if (!_closing)
            {
                SetState(
                    Strings.Get("ConnectionStateIdleBadge"),
                    Strings.Get("ConnectionStateDisconnectedHeadline"),
                    Strings.Get("ConnectionStateDisconnectedDetail"),
                    "Surface2Brush");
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
        _activeSource = null;
        _activeMonitorName = string.Empty;

        SourcePickerOverlay.Visibility = Visibility.Collapsed;
        ActiveShareView.Visibility = Visibility.Collapsed;
        PreConnectView.Visibility = Visibility.Visible;
        LivePreviewImage.Source = null;
        PreviewPlaceholderText.Visibility = Visibility.Visible;

        if (session is not null)
        {
            session.InputReceived -= Session_InputReceived;
            session.InputApplyFailed -= Session_InputApplyFailed;
            session.SessionEnded -= Session_SessionEnded;
            try
            {
                await session.DisposeAsync();
            }
            catch
            {
                // Best-effort disposal.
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
        capture.BoundsChanged -= Capture_BoundsChanged;
        capture.PreviewFrameReady -= Capture_PreviewFrameReady;
        capture.Dispose();
    }

    private void ReleaseInput()
    {
        try
        {
            _input?.ReleaseAll();
        }
        catch
        {
            // Best-effort release.
        }
        finally
        {
            _input = null;
        }
    }

    private void ShowActiveShareView()
    {
        PreConnectView.Visibility = Visibility.Collapsed;
        ActiveShareView.Visibility = Visibility.Visible;
        UpdateActiveShareHeader();
        UpdateDiagnostics();
    }

    private void UpdateActiveShareHeader()
    {
        string sourceTitle = _activeSource?.Title ?? Strings.Get("PlaceholderDash");
        ActiveMonitorTitleText.Text = $"{_activeMonitorName}  ·  {sourceTitle}";
    }

    private void UpdateDiagnostics()
    {
        SecureSessionClient? session = _session;
        ScreenCaptureLoop? capture = _capture;
        if (session is null || capture is null)
        {
            return;
        }

        TimeSpan elapsed = _sessionStartedTimestamp > 0
            ? Stopwatch.GetElapsedTime(_sessionStartedTimestamp)
            : TimeSpan.Zero;
        string uptime = elapsed.TotalHours >= 1
            ? elapsed.ToString(@"hh\:mm\:ss")
            : elapsed.ToString(@"mm\:ss");

        int w = capture.OutputWidth > 0 ? capture.OutputWidth : (_activeSource?.Bounds.Width ?? 0);
        int h = capture.OutputHeight > 0 ? capture.OutputHeight : (_activeSource?.Bounds.Height ?? 0);

        ActiveStatsText.Text = session.LastRoundTripMs >= 0
            ? Strings.Format("ActiveStatsFormat", capture.MeasuredFps, session.LastRoundTripMs, w, h, uptime)
            : Strings.Format("ActiveStatsNoRttFormat", capture.MeasuredFps, w, h, uptime);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ConnectButton.Content = busy ? Strings.Get("ConnectButtonBusy") : Strings.Get("ConnectButton");
        CancelConnectButton.Visibility = busy && _session is not null ? Visibility.Visible : Visibility.Collapsed;
        UpdateControlStates();
    }

    private void UpdateControlStates()
    {
        bool hasSession = _session is not null;
        bool editable = !_busy && !hasSession;

        ConnectButton.IsEnabled = editable;
        RefreshButton.IsEnabled = editable && !_discovering;
        HostTextBox.IsEnabled = editable;
        PortTextBox.IsEnabled = editable;
        PairingCodeTextBox.IsEnabled = editable;
        DisconnectButton.IsEnabled = hasSession || _busy;
        SwitchSourceButton.IsEnabled = hasSession && _capture is not null;
    }

    private void SetState(string badge, string headline, string detail, string brushKey)
    {
        StateText.Text = badge;
        HeadlineText.Text = headline;
        DetailText.Text = detail;

        string indicatorKey = brushKey == "Surface2Brush" ? "MutedBrush" : brushKey;
        if (System.Windows.Application.Current.TryFindResource(indicatorKey) is System.Windows.Media.Brush indicatorBrush)
        {
            StateDot.Fill = indicatorBrush;
            StateBadge.BorderBrush = brushKey == "Surface2Brush"
                ? (System.Windows.Application.Current.TryFindResource("BorderBrush") as System.Windows.Media.Brush ?? indicatorBrush)
                : indicatorBrush;
            StatusAccentBar.Background = brushKey == "Surface2Brush"
                ? (System.Windows.Application.Current.TryFindResource("AccentCyanBrush") as System.Windows.Media.Brush ?? indicatorBrush)
                : indicatorBrush;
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
