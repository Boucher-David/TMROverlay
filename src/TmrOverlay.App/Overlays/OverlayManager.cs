using TmrOverlay.Core.Overlays;
using TmrOverlay.App.Overlays.Abstractions;
using TmrOverlay.App.Overlays.CarRadar;
using TmrOverlay.App.Overlays.Content;
using TmrOverlay.App.Overlays.DesignV2;
using TmrOverlay.App.Overlays.Flags;
using TmrOverlay.App.Overlays.FuelCalculator;
using TmrOverlay.App.Overlays.GarageCover;
using TmrOverlay.App.Overlays.GapToLeader;
using TmrOverlay.App.Overlays.InputState;
using TmrOverlay.App.Overlays.PitService;
using TmrOverlay.App.Overlays.Relative;
using TmrOverlay.App.Overlays.SettingsPanel;
using TmrOverlay.App.Overlays.SessionWeather;
using TmrOverlay.App.Overlays.SimpleTelemetry;
using TmrOverlay.App.Overlays.Standings;
using TmrOverlay.App.Overlays.StreamChat;
using TmrOverlay.App.Overlays.Styling;
using TmrOverlay.App.Overlays.TrackMap;
using TmrOverlay.App.Settings;
using TmrOverlay.App.Storage;
using TmrOverlay.Core.Fuel;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Settings;
using TmrOverlay.App.Telemetry;
using TmrOverlay.Core.Telemetry.Live;
using TmrOverlay.App.History;
using Microsoft.Extensions.Logging;
using TmrOverlay.App.Diagnostics;
using TmrOverlay.App.Diagnostics.Lan;
using TmrOverlay.App.OverlayBridge;
using TmrOverlay.App.Events;
using TmrOverlay.App.Localhost;
using TmrOverlay.App.Performance;
using TmrOverlay.App.Analysis;
using TmrOverlay.App.TrackMaps;
using TmrOverlay.App.Updates;

namespace TmrOverlay.App.Overlays;

internal sealed class OverlayManager : IDisposable
{
    private readonly AppSettingsStore _settingsStore;
    private readonly AppStorageOptions _storageOptions;
    private readonly DiagnosticsBundleService _diagnosticsBundleService;
    private readonly TelemetryCaptureState _telemetryCaptureState;
    private readonly OverlayBridgeSupportState _overlayBridgeSupportState;
    private readonly TelemetryEdgeCaseOptions _telemetryEdgeCaseOptions;
    private readonly LiveModelParityOptions _liveModelParityOptions;
    private readonly LiveOverlayDiagnosticsOptions _liveOverlayDiagnosticsOptions;
    private readonly PostRaceAnalysisOptions _postRaceAnalysisOptions;
    private readonly AppPerformanceState _performanceState;
    private readonly LiveOverlayWindowCaptureStore _liveOverlayWindowCaptureStore;
    private readonly ReleaseUpdateService _releaseUpdates;
    private readonly SessionPreviewState _sessionPreviewState;
    private readonly LocalhostOverlayOptions _localhostOverlayOptions;
    private readonly LocalhostOverlayState _localhostOverlayState;
    private readonly LanTelemetryShare _lanTelemetryShare;
    private readonly TrackMapStore _trackMapStore;
    private readonly StreamChatOverlaySource _streamChatSource;
    private readonly ILiveTelemetrySource _liveTelemetrySource;
    private readonly IOverlayBridgeFuelInputSource _overlayBridgeFuelInputSource;
    private readonly SessionHistoryQueryService _historyQueryService;
    private readonly FuelV2OverlayOptions _fuelV2OverlayOptions;
    private readonly FuelV2PitServiceTireHistoryQueryService? _fuelV2TireHistoryQueryService;
    private readonly FuelV2HistoryNormalBurnQueryService? _fuelV2NormalHistoryQueryService;
    private readonly FuelV2ModelReadinessQueryService? _fuelV2ModelReadinessQueryService;
    private readonly AppEventRecorder _events;
    private readonly ILogger<CarRadarForm> _carRadarLogger;
    private readonly ILogger<GapToLeaderForm> _gapToLeaderLogger;
    private readonly ILogger<RelativeForm> _relativeLogger;
    private readonly ILogger<StandingsForm> _standingsLogger;
    private readonly ILogger<TrackMapForm> _trackMapLogger;
    private readonly ILogger<StreamChatForm> _streamChatLogger;
    private readonly ILogger<SimpleTelemetryOverlayForm> _simpleTelemetryLogger;
    private readonly Dictionary<string, Form> _forms = [];
    private readonly Dictionary<string, double> _appliedScales = [];
    private readonly Dictionary<string, double> _appliedOpacities = [];
    private readonly System.Windows.Forms.Timer _sessionVisibilityTimer;
    private HistoricalComboIdentity? _fuelSizingCachedHistoryCombo;
    private SessionHistoryLookupResult? _fuelSizingCachedHistory;
    private DateTimeOffset _fuelSizingCachedHistoryAtUtc;
    private ApplicationSettings? _settings;
    private string? _appliedFontFamily;
    private string? _appliedUnitSystem;
    private Form? _settingsZOrderForm;
    private string? _selectedSettingsOverlayTabId;
    private bool _radarSettingsPreviewVisible;
    private bool _settingsOverlayActive;
    private bool _startupShown;
    private bool _applyingOverlaySettings;
    private bool _applyOverlaySettingsAgain;

    public event EventHandler? ApplicationExitRequested;

    public OverlayManager(
        AppSettingsStore settingsStore,
        AppStorageOptions storageOptions,
        DiagnosticsBundleService diagnosticsBundleService,
        TelemetryCaptureState telemetryCaptureState,
        OverlayBridgeSupportState overlayBridgeSupportState,
        TelemetryEdgeCaseOptions telemetryEdgeCaseOptions,
        LiveModelParityOptions liveModelParityOptions,
        LiveOverlayDiagnosticsOptions liveOverlayDiagnosticsOptions,
        PostRaceAnalysisOptions postRaceAnalysisOptions,
        AppPerformanceState performanceState,
        LiveOverlayWindowCaptureStore liveOverlayWindowCaptureStore,
        ReleaseUpdateService releaseUpdates,
        SessionPreviewState sessionPreviewState,
        LocalhostOverlayOptions localhostOverlayOptions,
        LocalhostOverlayState localhostOverlayState,
        LanTelemetryShare lanTelemetryShare,
        TrackMapStore trackMapStore,
        StreamChatOverlaySource streamChatSource,
        ILiveTelemetrySource liveTelemetrySource,
        IOverlayBridgeFuelInputSource overlayBridgeFuelInputSource,
        SessionHistoryQueryService historyQueryService,
        AppEventRecorder events,
        ILogger<CarRadarForm> carRadarLogger,
        ILogger<GapToLeaderForm> gapToLeaderLogger,
        ILogger<RelativeForm> relativeLogger,
        ILogger<StandingsForm> standingsLogger,
        ILogger<TrackMapForm> trackMapLogger,
        ILogger<StreamChatForm> streamChatLogger,
        ILogger<SimpleTelemetryOverlayForm> simpleTelemetryLogger,
        FuelV2OverlayOptions? fuelV2OverlayOptions = null,
        FuelV2PitServiceTireHistoryQueryService? fuelV2TireHistoryQueryService = null,
        FuelV2HistoryNormalBurnQueryService? fuelV2NormalHistoryQueryService = null,
        FuelV2ModelReadinessQueryService? fuelV2ModelReadinessQueryService = null)
    {
        _settingsStore = settingsStore;
        _storageOptions = storageOptions;
        _diagnosticsBundleService = diagnosticsBundleService;
        _telemetryCaptureState = telemetryCaptureState;
        _overlayBridgeSupportState = overlayBridgeSupportState;
        _telemetryEdgeCaseOptions = telemetryEdgeCaseOptions;
        _liveModelParityOptions = liveModelParityOptions;
        _liveOverlayDiagnosticsOptions = liveOverlayDiagnosticsOptions;
        _postRaceAnalysisOptions = postRaceAnalysisOptions;
        _performanceState = performanceState;
        _liveOverlayWindowCaptureStore = liveOverlayWindowCaptureStore;
        _releaseUpdates = releaseUpdates;
        _sessionPreviewState = sessionPreviewState;
        _localhostOverlayOptions = localhostOverlayOptions;
        _localhostOverlayState = localhostOverlayState;
        _lanTelemetryShare = lanTelemetryShare;
        _trackMapStore = trackMapStore;
        _streamChatSource = streamChatSource;
        _liveTelemetrySource = liveTelemetrySource;
        _overlayBridgeFuelInputSource = overlayBridgeFuelInputSource;
        _historyQueryService = historyQueryService;
        _fuelV2OverlayOptions = fuelV2OverlayOptions ?? FuelV2OverlayOptions.Disabled;
        _fuelV2TireHistoryQueryService = fuelV2TireHistoryQueryService;
        _fuelV2NormalHistoryQueryService = fuelV2NormalHistoryQueryService;
        _fuelV2ModelReadinessQueryService = fuelV2ModelReadinessQueryService;
        _events = events;
        _carRadarLogger = carRadarLogger;
        _gapToLeaderLogger = gapToLeaderLogger;
        _relativeLogger = relativeLogger;
        _standingsLogger = standingsLogger;
        _trackMapLogger = trackMapLogger;
        _streamChatLogger = streamChatLogger;
        _simpleTelemetryLogger = simpleTelemetryLogger;

        _sessionVisibilityTimer = new System.Windows.Forms.Timer
        {
            Interval = 1000
        };
        _sessionVisibilityTimer.Tick += (_, _) =>
        {
            _performanceState.RecordOverlayTimerTick("overlay-manager", 1000, visible: true, pauseEligible: false);
            ApplyOverlaySettings();
        };
    }

    public void ShowStartupOverlays()
    {
        if (_startupShown)
        {
            return;
        }

        _settings ??= _settingsStore.Load();
        EnsureManagedOverlaySettings();
        OpenSettingsOverlay();
        ApplyOverlaySettings();
        SaveSettings();
        _sessionVisibilityTimer.Start();
        _startupShown = true;
    }

    public void OpenSettingsOverlay()
    {
        _settings ??= _settingsStore.Load();
        EnsureManagedOverlaySettings();
        var defaultLocation = CenteredDefaultLocation(SettingsOverlayDefinition.Definition);
        var hadSettingsOverlay = _settings.Overlays.Any(overlay =>
            string.Equals(overlay.Id, SettingsOverlayDefinition.Definition.Id, StringComparison.OrdinalIgnoreCase));
        var settings = _settings.GetOrAddOverlay(
            SettingsOverlayDefinition.Definition.Id,
            SettingsOverlayDefinition.Definition.DefaultWidth,
            SettingsOverlayDefinition.Definition.DefaultHeight,
            defaultLocation.X,
            defaultLocation.Y);
        var settingsSizeChanged = EnsureSettingsOverlayFixedSize(settings);
        if (!hadSettingsOverlay
            || !IsOverlayOnVisibleScreen(
                settings,
                SettingsOverlayDefinition.Definition.DefaultWidth,
                SettingsOverlayDefinition.Definition.DefaultHeight))
        {
            CenterSettingsOverlay(settings);
        }

        var form = EnsureForm(
            SettingsOverlayDefinition.Definition.Id,
            () => new SettingsOverlayForm(
                _settings,
                ManagedOverlayDefinitions,
                _telemetryCaptureState,
                _overlayBridgeSupportState,
                _telemetryEdgeCaseOptions,
                _liveModelParityOptions,
                _liveOverlayDiagnosticsOptions,
                _postRaceAnalysisOptions,
                _performanceState,
                _releaseUpdates,
                _sessionPreviewState,
                _storageOptions,
                _localhostOverlayOptions,
                _localhostOverlayState,
                _lanTelemetryShare,
                _liveTelemetrySource,
                _diagnosticsBundleService,
                _events,
                settings,
                SaveSettings,
                ApplyOverlaySettings,
                RequestApplicationExit,
                SelectSettingsOverlayTab));
        WireSettingsEmergencyZOrder(form);
        form.Location = new Point(settings.X, settings.Y);
        form.ClientSize = new Size(
            SettingsOverlayDefinition.Definition.DefaultWidth,
            SettingsOverlayDefinition.Definition.DefaultHeight);
        form.Opacity = 1d;
        form.TopMost = false;
        if (!form.Visible)
        {
            form.Show();
        }
        else if (form.WindowState == FormWindowState.Minimized)
        {
            form.WindowState = FormWindowState.Normal;
        }

        _settingsOverlayActive = true;
        ApplyEmergencyOverlayZOrder();
        if (settingsSizeChanged)
        {
            SaveSettings();
        }

        form.Activate();
        form.BringToFront();
    }

    public bool HasEnabledManagedOverlays()
    {
        _settings ??= _settingsStore.Load();
        EnsureManagedOverlaySettings();
        return OverlayRecoveryPolicy.HasEnabledManagedOverlays(_settings, ManagedOverlayDefinitions);
    }

    public int DisableManagedOverlays()
    {
        _settings ??= _settingsStore.Load();
        EnsureManagedOverlaySettings();

        var managedDefinitions = ManagedOverlayDefinitions;
        var disabledCount = OverlayRecoveryPolicy.DisableManagedOverlays(_settings, managedDefinitions);
        var managedOverlayIds = managedDefinitions
            .Select(definition => definition.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var pair in _forms.ToArray())
        {
            if (!managedOverlayIds.Contains(pair.Key))
            {
                continue;
            }

            var form = pair.Value;
            if (form.IsDisposed)
            {
                continue;
            }

            if (form.TopMost)
            {
                form.TopMost = false;
            }

            if (form.Visible)
            {
                form.Hide();
            }
        }

        if (disabledCount > 0)
        {
            _events.Record("overlays_disabled_from_tray", new Dictionary<string, string?>
            {
                ["disabledCount"] = disabledCount.ToString()
            });
            SaveSettings();
            ApplyOverlaySettings();
        }

        return disabledCount;
    }

    public void Dispose()
    {
        _sessionVisibilityTimer.Stop();
        _sessionVisibilityTimer.Dispose();

        foreach (var form in _forms.Values.ToArray())
        {
            form.Close();
            form.Dispose();
        }

        _forms.Clear();
        _appliedScales.Clear();
        _appliedOpacities.Clear();
    }

    private IReadOnlyList<OverlayDefinition> ManagedOverlayDefinitions =>
    [
        StandingsOverlayDefinition.Definition,
        FuelCalculatorOverlayDefinition.Definition,
        RelativeOverlayDefinition.Definition,
        TrackMapOverlayDefinition.Definition,
        StreamChatOverlayDefinition.Definition,
        GarageCoverOverlayDefinition.Definition,
        FlagsOverlayDefinition.Definition,
        SessionWeatherOverlayDefinition.Definition,
        PitServiceOverlayDefinition.Definition,
        InputStateOverlayDefinition.Definition,
        CarRadarOverlayDefinition.Definition,
        GapToLeaderOverlayDefinition.Definition
    ];

    private IReadOnlyList<OverlayRegistration> ManagedOverlayRegistrations =>
    [
        new OverlayRegistration(
            StandingsOverlayDefinition.Definition,
            settings => CreateLiveOverlayForm(
                DesignV2LiveOverlayKind.Standings,
                StandingsOverlayDefinition.Definition,
                settings,
                _standingsLogger,
                () => new StandingsForm(
                    _liveTelemetrySource,
                    _standingsLogger,
                    _performanceState,
                    settings,
                    SelectedFontFamily,
                    SaveSettings)),
            24,
            190),
        new OverlayRegistration(
            FuelCalculatorOverlayDefinition.Definition,
            settings => CreateLiveOverlayForm(
                DesignV2LiveOverlayKind.FuelCalculator,
                FuelCalculatorOverlayDefinition.Definition,
                settings,
                _simpleTelemetryLogger,
                () => new FuelCalculatorForm(
                    _liveTelemetrySource,
                    _historyQueryService,
                    _performanceState,
                    settings,
                    SelectedFontFamily,
                    SelectedUnitSystem,
                    SaveSettings,
                    _overlayBridgeFuelInputSource)),
            24,
            550),
        new OverlayRegistration(
            RelativeOverlayDefinition.Definition,
            settings => CreateLiveOverlayForm(
                DesignV2LiveOverlayKind.Relative,
                RelativeOverlayDefinition.Definition,
                settings,
                _relativeLogger,
                () => new RelativeForm(
                    _liveTelemetrySource,
                    _relativeLogger,
                    _performanceState,
                    settings,
                    SelectedFontFamily,
                    SaveSettings)),
            650,
            24),
        new OverlayRegistration(
            TrackMapOverlayDefinition.Definition,
            settings => CreateLiveOverlayForm(
                DesignV2LiveOverlayKind.TrackMap,
                TrackMapOverlayDefinition.Definition,
                settings,
                _trackMapLogger,
                () => new TrackMapForm(
                    _liveTelemetrySource,
                    _trackMapStore,
                    _trackMapLogger,
                    _performanceState,
                    settings,
                    SelectedFontFamily,
                    SaveSettings)),
            650,
            400),
        new OverlayRegistration(
            StreamChatOverlayDefinition.Definition,
            settings => CreateLiveOverlayForm(
                DesignV2LiveOverlayKind.StreamChat,
                StreamChatOverlayDefinition.Definition,
                settings,
                _streamChatLogger,
                () => new StreamChatForm(
                    _settingsStore,
                    _streamChatSource,
                    _streamChatLogger,
                    _performanceState,
                    settings,
                    SelectedFontFamily,
                    SaveSettings)),
            1490,
            24),
        new OverlayRegistration(
            FlagsOverlayDefinition.Definition,
            settings => CreateLiveOverlayForm(
                DesignV2LiveOverlayKind.Flags,
                FlagsOverlayDefinition.Definition,
                settings,
                _simpleTelemetryLogger,
                () => new FlagsOverlayForm(
                    _liveTelemetrySource,
                    _simpleTelemetryLogger,
                    _performanceState,
                    settings,
                    SaveSettings)),
            DefaultOverlayLocation(FlagsOverlayDefinition.Definition).X,
            DefaultOverlayLocation(FlagsOverlayDefinition.Definition).Y),
        new OverlayRegistration(
            SessionWeatherOverlayDefinition.Definition,
            settings => CreateLiveOverlayForm(
                DesignV2LiveOverlayKind.SessionWeather,
                SessionWeatherOverlayDefinition.Definition,
                settings,
                _simpleTelemetryLogger,
                () => new SimpleTelemetryOverlayForm(
                    SessionWeatherOverlayDefinition.Definition,
                    _liveTelemetrySource,
                    _simpleTelemetryLogger,
                    _performanceState,
                    settings,
                    SelectedFontFamily,
                    SelectedUnitSystem,
                    new SimpleTelemetryOverlayMetrics(
                        AppPerformanceMetricIds.OverlaySessionWeatherRefresh,
                        AppPerformanceMetricIds.OverlaySessionWeatherSnapshot,
                        AppPerformanceMetricIds.OverlaySessionWeatherViewModel,
                        AppPerformanceMetricIds.OverlaySessionWeatherApplyUi,
                        AppPerformanceMetricIds.OverlaySessionWeatherRows,
                        AppPerformanceMetricIds.OverlaySessionWeatherPaint),
                    SessionWeatherOverlayViewModel.CreateBuilder(settings),
                    SaveSettings)),
            1070,
            24),
        new OverlayRegistration(
            PitServiceOverlayDefinition.Definition,
            settings => CreateLiveOverlayForm(
                DesignV2LiveOverlayKind.PitService,
                PitServiceOverlayDefinition.Definition,
                settings,
                _simpleTelemetryLogger,
                () => new SimpleTelemetryOverlayForm(
                    PitServiceOverlayDefinition.Definition,
                    _liveTelemetrySource,
                    _simpleTelemetryLogger,
                    _performanceState,
                    settings,
                    SelectedFontFamily,
                    SelectedUnitSystem,
                    new SimpleTelemetryOverlayMetrics(
                        AppPerformanceMetricIds.OverlayPitServiceRefresh,
                        AppPerformanceMetricIds.OverlayPitServiceSnapshot,
                        AppPerformanceMetricIds.OverlayPitServiceViewModel,
                        AppPerformanceMetricIds.OverlayPitServiceApplyUi,
                        AppPerformanceMetricIds.OverlayPitServiceRows,
                        AppPerformanceMetricIds.OverlayPitServicePaint),
                    PitServiceOverlayViewModel.CreateBuilder(settings),
                    SaveSettings)),
            1070,
            320),
        new OverlayRegistration(
            InputStateOverlayDefinition.Definition,
            settings => CreateLiveOverlayForm(
                DesignV2LiveOverlayKind.InputState,
                InputStateOverlayDefinition.Definition,
                settings,
                _simpleTelemetryLogger,
                () => new InputStateOverlayForm(
                    _liveTelemetrySource,
                    _simpleTelemetryLogger,
                    _performanceState,
                    settings,
                    SelectedFontFamily,
                    SelectedUnitSystem,
                    SaveSettings)),
            1070,
            590),
        new OverlayRegistration(
            CarRadarOverlayDefinition.Definition,
            settings => CreateLiveOverlayForm(
                DesignV2LiveOverlayKind.CarRadar,
                CarRadarOverlayDefinition.Definition,
                settings,
                _carRadarLogger,
                () => new CarRadarForm(
                    _liveTelemetrySource,
                    _carRadarLogger,
                    _performanceState,
                    settings,
                    SelectedFontFamily,
                    SaveSettings)),
            650,
            24),
        new OverlayRegistration(
            GapToLeaderOverlayDefinition.Definition,
            settings => CreateLiveOverlayForm(
                DesignV2LiveOverlayKind.GapToLeader,
                GapToLeaderOverlayDefinition.Definition,
                settings,
                _gapToLeaderLogger,
                () => new GapToLeaderForm(
                    _liveTelemetrySource,
                    _gapToLeaderLogger,
                    _performanceState,
                    settings,
                    SelectedFontFamily,
                    SaveSettings)),
            650,
            260)
    ];

    private Form CreateLiveOverlayForm(
        DesignV2LiveOverlayKind kind,
        OverlayDefinition definition,
        OverlaySettings settings,
        ILogger logger,
        Func<Form> createLegacyForm)
    {
        if (!ShouldUseDesignV2Renderer(
                UseDesignV2LiveOverlays,
                kind,
                _fuelV2OverlayOptions.Enabled))
        {
            return createLegacyForm();
        }

        return new DesignV2LiveOverlayForm(
            kind,
            definition,
            _liveTelemetrySource,
            _trackMapStore,
            _historyQueryService,
            _streamChatSource,
            _performanceState,
            logger,
            settings,
            SelectedFontFamily,
            SelectedUnitSystem,
            SaveSettings,
            _fuelV2OverlayOptions,
            _fuelV2TireHistoryQueryService,
            _fuelV2NormalHistoryQueryService,
            _fuelV2ModelReadinessQueryService,
            _overlayBridgeFuelInputSource);
    }

    private static bool UseDesignV2LiveOverlays
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable("TMR_WINDOWS_DESIGN_V2_LIVE_OVERLAYS");
            return configured is null
                || !configured.Equals("false", StringComparison.OrdinalIgnoreCase)
                    && !configured.Equals("0", StringComparison.OrdinalIgnoreCase)
                    && !configured.Equals("off", StringComparison.OrdinalIgnoreCase)
                    && !configured.Equals("no", StringComparison.OrdinalIgnoreCase);
        }
    }

    private void EnsureManagedOverlaySettings()
    {
        foreach (var definition in ManagedOverlayDefinitions)
        {
            var defaultLocation = DefaultOverlayLocation(definition);
            var overlay = _settings!.GetOrAddOverlay(
                definition.Id,
                definition.DefaultWidth,
                definition.DefaultHeight,
                defaultLocation.X,
                defaultLocation.Y,
                defaultEnabled: false,
                defaultOpacity: DefaultOverlayOpacity(definition));
            overlay.Scale = Math.Clamp(overlay.Scale, 0.6d, 2d);
            ApplyFlagsCompactPolicy(definition, overlay);

            if (UsesScaleDerivedSize(definition))
            {
                var size = ScaledOverlaySize(definition, overlay);
                overlay.Width = size.Width;
                overlay.Height = size.Height;
            }
            else if (overlay.Width <= 0 || overlay.Height <= 0)
            {
                overlay.Width = ScaleDimension(definition.DefaultWidth, overlay.Scale);
                overlay.Height = ScaleDimension(definition.DefaultHeight, overlay.Scale);
            }
        }
    }

    private static Point DefaultOverlayLocation(OverlayDefinition definition)
    {
        if (string.Equals(definition.Id, StandingsOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return new Point(24, 190);
        }

        if (string.Equals(definition.Id, FuelCalculatorOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return new Point(24, 550);
        }

        if (string.Equals(definition.Id, RelativeOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return new Point(650, 24);
        }

        if (string.Equals(definition.Id, TrackMapOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return new Point(650, 400);
        }

        if (string.Equals(definition.Id, StreamChatOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return new Point(1490, 24);
        }

        if (string.Equals(definition.Id, SessionWeatherOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return new Point(1070, 24);
        }

        if (string.Equals(definition.Id, PitServiceOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return new Point(1070, 320);
        }

        if (string.Equals(definition.Id, InputStateOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return new Point(1070, 590);
        }

        if (string.Equals(definition.Id, CarRadarOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return new Point(650, 24);
        }

        if (string.Equals(definition.Id, GapToLeaderOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return new Point(650, 260);
        }

        if (string.Equals(definition.Id, FlagsOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            return new Point(
                area.Left + Math.Max(0, (area.Width - definition.DefaultWidth) / 2),
                area.Top + 96);
        }

        return new Point(24, 24);
    }

    private static double DefaultOverlayOpacity(OverlayDefinition definition)
    {
        return string.Equals(definition.Id, TrackMapOverlayDefinition.Definition.Id, StringComparison.Ordinal)
            ? TrackMapBrowserSettings.Default.InternalOpacity
            : 1d;
    }

    private void ApplyOverlaySettings()
    {
        if (_settings is null)
        {
            return;
        }

        if (_applyingOverlaySettings)
        {
            _applyOverlaySettingsAgain = true;
            _performanceState.RecordOperation("overlay.manager.apply_settings.reentrant", TimeSpan.Zero);
            return;
        }

        _applyingOverlaySettings = true;
        try
        {
            do
            {
                _applyOverlaySettingsAgain = false;
                ApplyOverlaySettingsCore();
            }
            while (_applyOverlaySettingsAgain);
        }
        finally
        {
            _applyingOverlaySettings = false;
        }
    }

    private void ApplyOverlaySettingsCore()
    {
        var appSettings = _settings;
        if (appSettings is null)
        {
            return;
        }

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var succeeded = false;
        Form? activeSettingsForm = null;
        ReconcileSettingsOverlayActiveWithVisibility();
        RefreshRadarSettingsPreviewVisibility(applySettings: false);
        var restoreSettingsActiveAfterApply = _settingsOverlayActive
            && _forms.TryGetValue(SettingsOverlayDefinition.Definition.Id, out activeSettingsForm)
            && activeSettingsForm.Visible
            && !activeSettingsForm.IsDisposed;
        try
        {
            RecreateManagedFormsIfFontChanged();
            ApplyUnitSystemIfChanged();
            var liveSnapshot = _liveTelemetrySource.Snapshot();
            var liveTelemetryAvailable = IsLiveTelemetryAvailable(liveSnapshot);
            var currentSession = CurrentSessionKind(liveSnapshot);
            var registrations = ManagedOverlayRegistrations;
            foreach (var registration in registrations)
            {
                var settings = appSettings.GetOrAddOverlay(
                    registration.Definition.Id,
                    registration.Definition.DefaultWidth,
                    registration.Definition.DefaultHeight,
                    registration.DefaultX,
                    registration.DefaultY,
                    defaultEnabled: false,
                    defaultOpacity: DefaultOverlayOpacity(registration.Definition));
                var settingsPreview = settings.Enabled
                    && _radarSettingsPreviewVisible
                    && string.Equals(registration.Definition.Id, CarRadarOverlayDefinition.Definition.Id, StringComparison.Ordinal);
                var sessionAllowed = OverlaySessionPolicyEvaluator.IsAllowed(registration.Definition.Id, currentSession, liveSnapshot);
                var overlayLiveTelemetryAvailable = liveTelemetryAvailable || settingsPreview;
                var contextAvailability = EvaluateOverlayContext(registration.Definition, liveSnapshot);
                var contextAllowed = settingsPreview || contextAvailability.IsAvailable;
                var contentAllowed = HasEnabledOverlayContent(
                    registration.Definition,
                    settings,
                    currentSession,
                    contextAvailability);
                var shouldShow = ShouldShowManagedOverlay(
                    settings.Enabled,
                    sessionAllowed,
                    contextAllowed,
                    contentAllowed,
                    settingsPreview);

                if (string.Equals(registration.Definition.Id, FlagsOverlayDefinition.Definition.Id, StringComparison.Ordinal))
                {
                    ApplyFlagsRegistration(
                        registration,
                        settings,
                        managedEnabled: shouldShow,
                        sessionAllowed,
                        settingsPreview,
                        liveTelemetryAvailable: overlayLiveTelemetryAvailable,
                        currentSession,
                        liveSnapshot);
                    continue;
                }

                if (!shouldShow)
                {
                    if (_forms.TryGetValue(registration.Definition.Id, out var hiddenForm))
                    {
                        ApplyRadarSettingsPreview(hiddenForm, previewVisible: false);
                        ApplySettingsWindowInputProtection(hiddenForm);
                        if (hiddenForm.TopMost)
                        {
                            hiddenForm.TopMost = false;
                        }

                        hiddenForm.Hide();
                    }

                    RecordOverlayLifecycleState(
                        registration.Definition,
                        settings,
                        sessionAllowed,
                        settingsPreview,
                        desiredVisible: false,
                        liveTelemetryAvailable: overlayLiveTelemetryAvailable,
                        contextAvailability);
                    continue;
                }

                var form = EnsureForm(
                    registration.Definition.Id,
                    () => registration.Create(settings));
                var wasVisible = form.Visible;
                ApplyScaleIfChanged(
                    registration.Definition,
                    settings,
                    form,
                    sessionPreviewActive: _sessionPreviewState.Snapshot().Active,
                    currentSession,
                    ModelDrivenBaseSize(registration.Definition, settings, liveSnapshot, currentSession));
                ApplyOpacityIfChanged(registration.Definition, settings, form);
                ApplySettingsWindowInputProtection(form);
                ApplyRadarSettingsPreview(form, settingsPreview);
                var fadeAllowsVisible = ApplyLiveTelemetryFade(
                    registration.Definition,
                    form,
                    overlayLiveTelemetryAvailable,
                    immediate: !wasVisible);
                var settingsWindowActive = IsSettingsWindowActiveAndVisible();
                if (fadeAllowsVisible)
                {
                    ApplyOverlayTopMost(settings, form, settingsWindowActive);
                    if (!form.Visible)
                    {
                        form.Show();
                    }

                    ApplyOverlayTopMost(settings, form, settingsWindowActive);
                }
                else
                {
                    if (form.TopMost)
                    {
                        form.TopMost = false;
                    }

                    if (form.Visible)
                    {
                        form.Hide();
                    }
                }

                ApplySettingsWindowInputProtection(form);
                RecordOverlayLifecycleState(
                    registration.Definition,
                    settings,
                    sessionAllowed,
                    settingsPreview,
                    desiredVisible: true,
                    liveTelemetryAvailable: overlayLiveTelemetryAvailable,
                    contextAvailability);
            }

            if (restoreSettingsActiveAfterApply
                && activeSettingsForm is not null
                && IsSettingsFormActiveAndVisible(activeSettingsForm))
            {
                _settingsOverlayActive = true;
            }

            ApplyEmergencyOverlayZOrder();
            succeeded = true;
        }
        finally
        {
            _performanceState.RecordOperation(
                AppPerformanceMetricIds.OverlayManagerApplySettings,
                started,
                succeeded);
        }
    }

    private static string SelectedFontFamily => OverlayTheme.DefaultFontFamily;

    private string SelectedUnitSystem =>
        string.Equals(_settings?.General.UnitSystem, "Imperial", StringComparison.OrdinalIgnoreCase)
            ? "Imperial"
            : "Metric";

    private Form EnsureForm(string overlayId, Func<Form> createForm)
    {
        if (_forms.TryGetValue(overlayId, out var existing) && !existing.IsDisposed)
        {
            return existing;
        }

        var form = createForm();
        _forms[overlayId] = form;
        return form;
    }

    private void SaveSettings()
    {
        if (_settings is not null)
        {
            _settingsStore.Save(_settings);
        }
    }

    private void RequestApplicationExit()
    {
        ApplicationExitRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SelectSettingsOverlayTab(string? overlayId)
    {
        _selectedSettingsOverlayTabId = overlayId;
        RefreshRadarSettingsPreviewVisibility(applySettings: true);
    }

    private void RefreshRadarSettingsPreviewVisibility(bool applySettings)
    {
        var radarSettings = _settings?.GetOrAddOverlay(
            CarRadarOverlayDefinition.Definition.Id,
            CarRadarOverlayDefinition.Definition.DefaultWidth,
            CarRadarOverlayDefinition.Definition.DefaultHeight,
            defaultEnabled: false);
        var radarPreviewVisible = ShouldShowRadarSettingsPreview(
            _selectedSettingsOverlayTabId,
            IsSettingsWindowActiveAndVisible(),
            radarSettings?.Enabled == true);
        if (_radarSettingsPreviewVisible == radarPreviewVisible)
        {
            return;
        }

        _radarSettingsPreviewVisible = radarPreviewVisible;
        if (applySettings)
        {
            var trace = _lanTelemetryShare.ActiveSettingsInputTrace;
            var target = radarPreviewVisible ? "enabled" : "disabled";
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            trace?.Record("radar-preview-apply-started", _selectedSettingsOverlayTabId, target);
            ApplyOverlaySettings();
            trace?.Record("radar-preview-apply-completed", _selectedSettingsOverlayTabId, target, started);
        }
    }

    internal static bool ShouldShowRadarSettingsPreview(
        string? selectedSettingsOverlayTabId,
        bool settingsWindowActiveAndVisible,
        bool radarOverlayEnabled)
    {
        return settingsWindowActiveAndVisible
            && radarOverlayEnabled
            && string.Equals(selectedSettingsOverlayTabId, CarRadarOverlayDefinition.Definition.Id, StringComparison.Ordinal);
    }

    // Kept as the explicit native-manager seam so the shared visibility
    // invariant is regression-tested with the same decision that reaches the
    // special Flags registration and every ordinary managed form.
    internal static bool ShouldShowManagedOverlay(
        bool isUserEnabled,
        bool isSessionAllowed,
        bool hasRequiredContext,
        bool hasEnabledContent,
        bool isSettingsPreview)
    {
        return OverlayVisibilityPolicy.ShouldShowManagedOverlay(
            isUserEnabled,
            isSessionAllowed,
            hasRequiredContext,
            hasEnabledContent,
            isSettingsPreview);
    }

    private static void ApplyRadarSettingsPreview(Form form, bool previewVisible)
    {
        if (form is CarRadarForm radar)
        {
            radar.SetSettingsPreviewVisible(previewVisible);
        }
        else if (form is DesignV2LiveOverlayForm designV2)
        {
            designV2.SetSettingsPreviewVisible(previewVisible);
        }
    }

    private void ApplyScaleIfChanged(
        OverlayDefinition definition,
        OverlaySettings settings,
        Form form,
        bool sessionPreviewActive,
        OverlaySessionKind? sessionKind,
        Size? modelDrivenBaseSize)
    {
        var size = TargetOverlayClientSizeForApply(
            definition,
            settings,
            form.ClientSize,
            sessionPreviewActive,
            sessionKind,
            modelDrivenBaseSize);
        if (_appliedScales.TryGetValue(definition.Id, out var appliedScale)
            && Math.Abs(appliedScale - settings.Scale) < 0.001d
            && form.ClientSize == size)
        {
            return;
        }

        form.ClientSize = size;
        _appliedScales[definition.Id] = settings.Scale;
    }

    internal static Size TargetOverlayClientSizeForApply(
        OverlayDefinition definition,
        OverlaySettings settings,
        Size currentSize,
        bool sessionPreviewActive,
        OverlaySessionKind? sessionKind = null,
        Size? modelDrivenBaseSize = null)
    {
        settings.Scale = Math.Clamp(settings.Scale, 0.6d, 2d);
        ApplyFlagsCompactPolicy(definition, settings);
        var persistedHeight = settings.Height;
        var size = modelDrivenBaseSize is { } baseSize
            ? new Size(
                ScaleDimension(baseSize.Width, settings.Scale),
                ScaleDimension(baseSize.Height, settings.Scale))
            : ScaledOverlaySize(definition, settings, sessionKind);
        settings.Width = size.Width;
        settings.Height = size.Height;
        return ShouldPreserveExpandedStandingsClientSize(
            definition,
            currentSize,
            size,
            persistedHeight,
            sessionPreviewActive)
            ? currentSize
            : size;
    }

    private Size? ModelDrivenBaseSize(
        OverlayDefinition definition,
        OverlaySettings settings,
        LiveTelemetrySnapshot snapshot,
        OverlaySessionKind? sessionKind)
    {
        var now = DateTimeOffset.UtcNow;
        if (string.Equals(definition.Id, FuelCalculatorOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            if (_fuelV2OverlayOptions.Enabled)
            {
                var tireHistory = _fuelV2TireHistoryQueryService?.Lookup(
                    snapshot.Context,
                    snapshot.Models.PitService.Request);
                var normalHistory = _fuelV2NormalHistoryQueryService?.Lookup(snapshot.Context);
                var modelReadiness = _fuelV2ModelReadinessQueryService?.Lookup(snapshot.Context);
                var v2ViewModel = FuelV2OverlayViewModel.From(
                    snapshot,
                    SelectedUnitSystem,
                    now,
                    settings,
                    tireHistory,
                    normalHistory,
                    modelReadiness);
                return OverlayContentSizing.FuelCalculatorSizeForMetricSections(
                    definition,
                    settings,
                    sessionKind,
                    v2ViewModel.Overlay.MetricSections,
                    contentWidth: OverlayGeometryContracts.MetricRows.FuelV2WorkbenchWidth,
                    hasRenderedHeader: HasRenderedHeaderChrome(settings, snapshot));
            }

            var strategyModel = OverlayBridgeFuelStrategyModelResolver.Resolve(
                snapshot,
                now,
                LookupFuelSizingHistory,
                _overlayBridgeFuelInputSource);
            if (!strategyModel.IsAvailable)
            {
                return null;
            }

            var viewModel = FuelCalculatorViewModel.From(
                strategyModel,
                showAdvice: false,
                SelectedUnitSystem,
                maximumRows: 6,
                contentSettings: settings);
            return OverlayContentSizing.FuelCalculatorSizeForMetricSections(
                definition,
                settings,
                sessionKind,
                viewModel.MetricSections,
                clampToDefaultHeight: !FuelLapsWorkbenchViewModel.Enabled,
                hasRenderedHeader: HasRenderedHeaderChrome(settings, snapshot));
        }

        if (string.Equals(definition.Id, PitServiceOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            var viewModel = PitServiceOverlayViewModel.From(snapshot, now, SelectedUnitSystem, settings);
            return SimpleTelemetryModelDrivenBaseSize(definition, settings, sessionKind, viewModel);
        }

        if (string.Equals(definition.Id, SessionWeatherOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            var viewModel = SessionWeatherOverlayViewModel.From(snapshot, now, SelectedUnitSystem, settings);
            return SimpleTelemetryModelDrivenBaseSize(definition, settings, sessionKind, viewModel);
        }

        return null;
    }

    private static bool HasRenderedHeaderChrome(
        OverlaySettings settings,
        LiveTelemetrySnapshot snapshot)
    {
        return (OverlayChromeSettings.ShowHeaderTimeRemaining(settings, snapshot)
                && !string.IsNullOrWhiteSpace(OverlayHeaderTimeFormatter.FormatTimeRemaining(snapshot)))
            || OverlayTimingChrome.LapProgress(settings, snapshot) is not null
            || OverlayTimingChrome.SdkHeaderItems(settings, snapshot, "Metric").Count > 0;
    }

    private static Size? SimpleTelemetryModelDrivenBaseSize(
        OverlayDefinition definition,
        OverlaySettings settings,
        OverlaySessionKind? sessionKind,
        SimpleTelemetryOverlayViewModel viewModel)
    {
        return viewModel.MetricSections.Any(section => section.Rows.Count > 0)
            || viewModel.Sections.Any(section => section.Rows.Count > 0)
            ? OverlayContentSizing.SimpleTelemetrySizeForRenderedSections(
                definition,
                settings,
                sessionKind,
                viewModel.MetricSections,
                viewModel.Sections)
            : null;
    }

    private SessionHistoryLookupResult LookupFuelSizingHistory(HistoricalComboIdentity combo)
    {
        var now = DateTimeOffset.UtcNow;
        if (_fuelSizingCachedHistory is not null
            && SameHistoricalCombo(_fuelSizingCachedHistoryCombo, combo)
            && now - _fuelSizingCachedHistoryAtUtc <= TimeSpan.FromSeconds(30))
        {
            return _fuelSizingCachedHistory;
        }

        _fuelSizingCachedHistory = _historyQueryService.Lookup(combo);
        _fuelSizingCachedHistoryCombo = combo;
        _fuelSizingCachedHistoryAtUtc = now;
        return _fuelSizingCachedHistory;
    }

    private static bool SameHistoricalCombo(HistoricalComboIdentity? left, HistoricalComboIdentity right)
    {
        return left is not null
            && string.Equals(left.CarKey, right.CarKey, StringComparison.Ordinal)
            && string.Equals(left.TrackKey, right.TrackKey, StringComparison.Ordinal)
            && string.Equals(left.SessionKey, right.SessionKey, StringComparison.Ordinal);
    }

    internal static bool ShouldPreserveExpandedStandingsClientSize(
        OverlayDefinition definition,
        Size currentSize,
        Size targetSize,
        int persistedHeight,
        bool sessionPreviewActive = false)
    {
        return string.Equals(definition.Id, StandingsOverlayDefinition.Definition.Id, StringComparison.Ordinal)
            && !sessionPreviewActive
            && currentSize.Width == targetSize.Width
            && currentSize.Height > targetSize.Height
            && currentSize.Height != persistedHeight;
    }

    private void ApplyOpacityIfChanged(OverlayDefinition definition, OverlaySettings settings, Form form)
    {
        if (!definition.ShowOpacityControl)
        {
            if (!_appliedOpacities.TryGetValue(definition.Id, out var appliedOpacity)
                || Math.Abs(appliedOpacity - 1d) > 0.001d)
            {
                if (form is PersistentOverlayForm persistent)
                {
                    persistent.SetBaseOverlayOpacity(1d);
                }
                else if (Math.Abs(form.Opacity - 1d) > 0.001d)
                {
                    form.Opacity = 1d;
                }

                _appliedOpacities[definition.Id] = 1d;
            }

            return;
        }

        var minimumOpacity = string.Equals(definition.Id, TrackMapOverlayDefinition.Definition.Id, StringComparison.Ordinal)
            ? 0d
            : 0.2d;
        settings.Opacity = Math.Clamp(settings.Opacity, minimumOpacity, 1d);
        var opacityChanged = !_appliedOpacities.TryGetValue(definition.Id, out var previousOpacity)
            || Math.Abs(previousOpacity - settings.Opacity) > 0.001d;
        if (string.Equals(definition.Id, TrackMapOverlayDefinition.Definition.Id, StringComparison.Ordinal)
            && (form is TrackMapForm || form is DesignV2LiveOverlayForm))
        {
            if (opacityChanged || !_appliedOpacities.ContainsKey(definition.Id))
            {
                if (form is PersistentOverlayForm persistent)
                {
                    persistent.SetBaseOverlayOpacity(1d);
                }
                else if (Math.Abs(form.Opacity - 1d) > 0.001d)
                {
                    form.Opacity = 1d;
                }

                _appliedOpacities[definition.Id] = settings.Opacity;
                form.Invalidate();
            }

            return;
        }

        if (!opacityChanged)
        {
            return;
        }

        if (form is PersistentOverlayForm persistentForm)
        {
            persistentForm.SetBaseOverlayOpacity(settings.Opacity);
        }
        else if (Math.Abs(form.Opacity - settings.Opacity) > 0.001d)
        {
            form.Opacity = settings.Opacity;
        }

        _appliedOpacities[definition.Id] = settings.Opacity;
    }

    private void RecreateManagedFormsIfFontChanged()
    {
        var fontFamily = SelectedFontFamily;
        if (_appliedFontFamily is null)
        {
            _appliedFontFamily = fontFamily;
            return;
        }

        if (string.Equals(_appliedFontFamily, fontFamily, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var existingFormCount = _forms
            .Where(pair => ManagedOverlayDefinitions.Any(definition => string.Equals(definition.Id, pair.Key, StringComparison.Ordinal)))
            .Count(pair => !pair.Value.IsDisposed);
        var recreatedFormCount = 0;
        foreach (var definition in ManagedOverlayDefinitions)
        {
            if (!_forms.Remove(definition.Id, out var form))
            {
                continue;
            }

            form.Close();
            form.Dispose();
            _appliedScales.Remove(definition.Id);
            _appliedOpacities.Remove(definition.Id);
            recreatedFormCount++;
        }

        _performanceState.RecordOverlaySettingsMutation(
            "font_family",
            DateTimeOffset.UtcNow,
            existingFormCount,
            updatedFormCount: 0,
            recreatedFormCount);
        _appliedFontFamily = fontFamily;
    }

    private void ApplyUnitSystemIfChanged()
    {
        var unitSystem = SelectedUnitSystem;
        if (_appliedUnitSystem is null)
        {
            _appliedUnitSystem = unitSystem;
            return;
        }

        if (string.Equals(_appliedUnitSystem, unitSystem, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var existingForms = _forms
            .Where(pair => ManagedOverlayDefinitions.Any(definition => string.Equals(definition.Id, pair.Key, StringComparison.Ordinal)))
            .Select(pair => pair.Value)
            .Where(form => !form.IsDisposed)
            .ToArray();
        var updatedFormCount = 0;
        foreach (var form in existingForms)
        {
            if (form is not IUnitSystemAwareOverlay unitAware)
            {
                continue;
            }

            unitAware.SetUnitSystem(unitSystem);
            updatedFormCount++;
        }

        _performanceState.RecordOverlaySettingsMutation(
            "unit_system",
            DateTimeOffset.UtcNow,
            existingForms.Length,
            updatedFormCount,
            recreatedFormCount: 0);
        _appliedUnitSystem = unitSystem;
    }

    private OverlaySessionKind? CurrentSessionKind(LiveTelemetrySnapshot snapshot)
    {
        return OverlayAvailabilityEvaluator.CurrentSessionKind(snapshot);
    }

    private static bool IsLiveTelemetryAvailable(LiveTelemetrySnapshot snapshot)
    {
        return OverlayAvailabilityEvaluator.FromSnapshot(snapshot, DateTimeOffset.UtcNow).IsAvailable;
    }

    private LiveLocalStrategyContextSnapshot EvaluateOverlayContext(
        OverlayDefinition definition,
        LiveTelemetrySnapshot snapshot)
    {
        if (_fuelV2OverlayOptions.Enabled
            && string.Equals(
                definition.Id,
                FuelCalculatorOverlayDefinition.Definition.Id,
                StringComparison.Ordinal))
        {
            return LiveLocalStrategyContext.ForFuelV2FactualDisplay(
                snapshot,
                DateTimeOffset.UtcNow);
        }

        return LiveLocalStrategyContext.ForRequirement(
            snapshot,
            DateTimeOffset.UtcNow,
            definition.ContextRequirement);
    }

    private bool ApplyLiveTelemetryFade(
        OverlayDefinition definition,
        Form form,
        bool liveTelemetryAvailable,
        bool immediate)
    {
        if (form is not PersistentOverlayForm persistent)
        {
            return true;
        }

        var shouldBeVisible = !definition.FadeWhenLiveTelemetryUnavailable || liveTelemetryAvailable;
        var modelOwnsFade = form is DesignV2LiveOverlayForm { OwnsTelemetryVisibility: true };
        if (!modelOwnsFade)
        {
            persistent.SetLiveTelemetryAvailable(shouldBeVisible, immediate);
        }
        _performanceState.RecordOverlayLiveTelemetryState(
            definition.Id,
            DateTimeOffset.UtcNow,
            liveTelemetryAvailable,
            persistent.LiveTelemetryFadeAlpha);
        return modelOwnsFade || shouldBeVisible || persistent.EffectiveOverlayOpacity > 0.01d;
    }

    private void RecordOverlayLifecycleState(
        OverlayDefinition definition,
        OverlaySettings settings,
        bool sessionAllowed,
        bool settingsPreview,
        bool desiredVisible,
        bool liveTelemetryAvailable,
        LiveLocalStrategyContextSnapshot? contextAvailability = null)
    {
        var hasForm = _forms.TryGetValue(definition.Id, out var form) && !form.IsDisposed;
        var actualVisible = hasForm && form!.Visible;
        var fadeAlpha = form is PersistentOverlayForm persistent
            ? persistent.LiveTelemetryFadeAlpha
            : 1d;
        var effectiveOpacity = hasForm ? form!.Opacity : 0d;
        var fadedUnavailable = definition.FadeWhenLiveTelemetryUnavailable && !liveTelemetryAvailable && fadeAlpha <= 0.01d;
        var pauseEligible = hasForm && (!desiredVisible || !actualVisible || effectiveOpacity <= 0.001d || fadedUnavailable);
        _performanceState.RecordOverlayLifecycleState(
            definition.Id,
            DateTimeOffset.UtcNow,
            settings.Enabled,
            sessionAllowed,
            settingsPreview,
            desiredVisible,
            actualVisible,
            hasForm,
            liveTelemetryAvailable,
            contextAvailability?.IsAvailable ?? true,
            fadeAlpha,
            definition.FadeWhenLiveTelemetryUnavailable,
            pauseEligible,
            effectiveOpacity);
        var bounds = hasForm
            ? form!.Bounds
            : new Rectangle(settings.X, settings.Y, settings.Width, settings.Height);
        var isInputTransparent = form is PersistentOverlayForm { IsEffectivelyInputTransparent: true };
        var noActivate = form is PersistentOverlayForm;
        var settingsWindowVisible = TryGetVisibleSettingsForm(out var settingsForm);
        var intersectsSettingsWindow = hasForm
            && actualVisible
            && settingsWindowVisible
            && OverlayInputBounds(form!).IntersectsWith(settingsForm.Bounds);
        var settingsWindowInputProtected = hasForm && ShouldProtectSettingsWindowInput(form!);
        var nativeDiagnostics = NativeOverlayDiagnostics(hasForm ? form : null);
        _liveOverlayWindowCaptureStore.RecordOverlayWindow(
            definition,
            settings,
            hasForm ? form : null,
            settings.Enabled,
            sessionAllowed,
            settingsPreview,
            desiredVisible,
            actualVisible,
            hasForm && form!.TopMost,
            liveTelemetryAvailable,
            definition.ContextRequirement.ToString(),
            contextAvailability?.IsAvailable ?? true,
            contextAvailability?.Reason ?? "not_required",
            _settingsOverlayActive,
            settingsWindowVisible,
            intersectsSettingsWindow,
            settingsWindowInputProtected,
            isInputTransparent,
            noActivate,
            nativeDiagnostics.Implementation,
            nativeDiagnostics.FormType,
            nativeDiagnostics.Renderer,
            nativeDiagnostics.BodyKind);
        _performanceState.RecordOverlayWindowState(
            definition.Id,
            DateTimeOffset.UtcNow,
            actualVisible,
            hasForm && form!.TopMost,
            settings.AlwaysOnTop,
            isInputTransparent,
            noActivate,
            _settingsOverlayActive,
            settingsWindowVisible,
            intersectsSettingsWindow,
            settingsWindowInputProtected,
            bounds.X,
            bounds.Y,
            bounds.Width,
            bounds.Height,
            hasForm ? form!.Opacity : settings.Opacity);
    }

    private static NativeOverlayWindowDiagnostics NativeOverlayDiagnostics(Form? form)
    {
        if (form is DesignV2LiveOverlayForm designV2)
        {
            return new NativeOverlayWindowDiagnostics(
                "native-v2",
                form.GetType().Name,
                $"design-v2/{designV2.DiagnosticKind}",
                designV2.DiagnosticBodyKind);
        }

        if (form is not null)
        {
            return new NativeOverlayWindowDiagnostics(
                "native-v1",
                form.GetType().Name,
                form.GetType().Name,
                null);
        }

        return new NativeOverlayWindowDiagnostics(
            UseDesignV2LiveOverlays ? "native-v2-not-created" : "native-v1-not-created",
            null,
            null,
            null);
    }

    private static int ScaleDimension(int defaultDimension, double scale)
    {
        return Math.Max(80, (int)Math.Round(defaultDimension * Math.Clamp(scale, 0.6d, 2d)));
    }

    private static Size ScaledOverlaySize(
        OverlayDefinition definition,
        OverlaySettings settings,
        OverlaySessionKind? sessionKind = null)
    {
        var baseSize = OverlayContentSizing.BaseSizeFor(definition, settings, sessionKind);

        return new Size(
            ScaleDimension(baseSize.Width, settings.Scale),
            ScaleDimension(baseSize.Height, settings.Scale));
    }

    private bool HasEnabledOverlayContent(
        OverlayDefinition definition,
        OverlaySettings settings,
        OverlaySessionKind? sessionKind,
        LiveLocalStrategyContextSnapshot contextAvailability)
    {
        if (_fuelV2OverlayOptions.Enabled
            && string.Equals(
                definition.Id,
                FuelCalculatorOverlayDefinition.Definition.Id,
                StringComparison.Ordinal))
        {
            return FuelContentPolicy.From(settings, sessionKind).HasV2RenderableContent(
                sessionKind,
                factualStateOnly: string.Equals(
                    contextAvailability.Reason,
                    "session_driver_camera_identity_fallback",
                    StringComparison.Ordinal));
        }

        return (OverlayContentSizing.HasRenderableContent(definition, settings, sessionKind)
                || CanRenderChromeWithoutBodyData(definition, settings, sessionKind))
            && GapWindowEnabled(definition, settings);
    }

    private static bool CanRenderChromeWithoutBodyData(
        OverlayDefinition definition,
        OverlaySettings settings,
        OverlaySessionKind? sessionKind)
    {
        return string.Equals(definition.Id, StandingsOverlayDefinition.Definition.Id, StringComparison.OrdinalIgnoreCase)
            && (OverlayChromeSettings.ShowHeaderTimeRemainingForSession(settings, sessionKind)
                || OverlayChromeSettings.ShowHeaderLapProgress(settings, sessionKind)
                || OverlayChromeSettings.ShowFooterFocusLapTimes(settings, sessionKind)
                || OverlayChromeSettings.HasSelectedSdkOptions(settings, sessionKind, "header")
                || OverlayChromeSettings.HasSelectedSdkOptions(settings, sessionKind, "footer"));
    }

    private static bool GapWindowEnabled(OverlayDefinition definition, OverlaySettings settings)
    {
        if (string.Equals(definition.Id, GapToLeaderOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return settings.GetIntegerOption(OverlayOptionKeys.GapCarsAhead, defaultValue: 5, minimum: 0, maximum: 12) > 0
                || settings.GetIntegerOption(OverlayOptionKeys.GapCarsBehind, defaultValue: 5, minimum: 0, maximum: 12) > 0;
        }

        return true;
    }

    private static bool UsesScaleDerivedSize(OverlayDefinition definition)
    {
        return definition.ShowScaleControl;
    }

    private static bool EnsureSettingsOverlayFixedSize(OverlaySettings settings)
    {
        var changed = false;
        var width = SettingsOverlayDefinition.Definition.DefaultWidth;
        var height = SettingsOverlayDefinition.Definition.DefaultHeight;
        if (settings.Width == DesignV2SettingsSurface.LogicalCanvasWidth
            && settings.Height == DesignV2SettingsSurface.LogicalCanvasHeight)
        {
            settings.X -= DesignV2SettingsSurface.WindowCanvasOffset.X;
            settings.Y -= DesignV2SettingsSurface.WindowCanvasOffset.Y;
            changed = true;
        }

        if (settings.Width != width || settings.Height != height)
        {
            settings.Width = width;
            settings.Height = height;
            changed = true;
        }

        if (Math.Abs(settings.Opacity - 1d) > 0.001d)
        {
            settings.Opacity = 1d;
            changed = true;
        }

        if (settings.AlwaysOnTop)
        {
            settings.AlwaysOnTop = false;
            changed = true;
        }

        return changed;
    }

    private static void CenterSettingsOverlay(OverlaySettings settings)
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var width = SettingsOverlayDefinition.Definition.DefaultWidth;
        var height = SettingsOverlayDefinition.Definition.DefaultHeight;
        settings.X = area.Left + Math.Max(0, (area.Width - width) / 2);
        settings.Y = area.Top + Math.Max(0, (area.Height - height) / 2);
    }

    private static bool IsOverlayOnVisibleScreen(OverlaySettings settings, int width, int height)
    {
        var bounds = new Rectangle(
            settings.X,
            settings.Y,
            Math.Max(1, width),
            Math.Max(1, height));
        return Screen.AllScreens.Any(screen => screen.WorkingArea.IntersectsWith(bounds));
    }

    private static void ApplyFlagsCompactPolicy(OverlayDefinition definition, OverlaySettings settings)
    {
        if (!string.Equals(definition.Id, FlagsOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            return;
        }

        var hadPrimaryScreenDefault = string.Equals(settings.ScreenId, FlagsOverlayDefinition.PrimaryScreenDefaultId, StringComparison.Ordinal);
        var hadFullScreenSize = settings.Width > FlagsOverlayDefinition.MaximumWidth
            || settings.Height > FlagsOverlayDefinition.MaximumHeight
            || (settings.Width >= 900 && settings.Height >= 500);
        var hadLegacyDefaultSize = settings.Width == 360
            && settings.Height == 170
            && Math.Abs(settings.Scale - 1d) < 0.001d;

        if (hadLegacyDefaultSize)
        {
            settings.Width = definition.DefaultWidth;
            settings.Height = definition.DefaultHeight;
            settings.ScreenId = null;
            return;
        }

        if (!hadPrimaryScreenDefault && !hadFullScreenSize)
        {
            if (settings.Width > 0
                && settings.Height > 0
                && Math.Abs(settings.Scale - 1d) < 0.001d)
            {
                var widthScale = settings.Width / (double)definition.DefaultWidth;
                var heightScale = settings.Height / (double)definition.DefaultHeight;
                settings.Scale = Math.Clamp((widthScale + heightScale) / 2d, 0.6d, 2d);
            }

            settings.ScreenId = null;
            return;
        }

        settings.Scale = 1d;
        settings.Width = definition.DefaultWidth;
        settings.Height = definition.DefaultHeight;
        var location = DefaultOverlayLocation(definition);
        settings.X = location.X;
        settings.Y = location.Y;
        settings.ScreenId = null;
    }

    private void ApplyFlagsRegistration(
        OverlayRegistration registration,
        OverlaySettings settings,
        bool managedEnabled,
        bool sessionAllowed,
        bool settingsPreview,
        bool liveTelemetryAvailable,
        OverlaySessionKind? sessionKind,
        LiveTelemetrySnapshot liveSnapshot)
    {
        if (!managedEnabled)
        {
            if (_forms.TryGetValue(registration.Definition.Id, out var hiddenForm))
            {
                if (hiddenForm is FlagsOverlayForm hiddenFlags)
                {
                    hiddenFlags.SetSettingsOverlayActive(_settingsOverlayActive);
                    hiddenFlags.SetManagedEnabled(false);
                }
                else if (hiddenForm is DesignV2LiveOverlayForm hiddenDesignV2)
                {
                    hiddenDesignV2.SetFlagsManagedState(false, _settingsOverlayActive);
                }

                ApplySettingsWindowInputProtection(hiddenForm);
                if (hiddenForm.TopMost)
                {
                    hiddenForm.TopMost = false;
                }

                hiddenForm.Hide();
            }

            RecordOverlayLifecycleState(
                registration.Definition,
                settings,
                sessionAllowed,
                settingsPreview,
                desiredVisible: false,
                liveTelemetryAvailable: liveTelemetryAvailable);
            return;
        }

        var form = EnsureForm(
            registration.Definition.Id,
            () => registration.Create(settings));
        var wasVisible = form.Visible;
        ApplyScaleIfChanged(
            registration.Definition,
            settings,
            form,
            sessionPreviewActive: _sessionPreviewState.Snapshot().Active,
            sessionKind,
            FlagsModelDrivenBaseSize(settings, liveSnapshot));
        ApplyOpacityIfChanged(registration.Definition, settings, form);
        ApplySettingsWindowInputProtection(form);
        var fadeAllowsVisible = ApplyLiveTelemetryFade(
            registration.Definition,
            form,
            liveTelemetryAvailable,
            immediate: !wasVisible);
        if (form is FlagsOverlayForm visibleFlags)
        {
            visibleFlags.SetSettingsOverlayActive(_settingsOverlayActive);
            visibleFlags.SetManagedEnabled(true);
            if (form.Visible)
            {
                ApplyOverlayTopMost(settings, form, IsSettingsWindowActiveAndVisible());
            }
        }
        else if (form is DesignV2LiveOverlayForm visibleDesignV2)
        {
            visibleDesignV2.SetFlagsManagedState(true, _settingsOverlayActive);
            if (fadeAllowsVisible)
            {
                var settingsWindowVisible = TryGetVisibleSettingsForm(out _);
                ApplyOverlayTopMost(settings, form, _settingsOverlayActive && settingsWindowVisible);
                if (!form.Visible)
                {
                    form.Show();
                }

                ApplyOverlayTopMost(settings, form, _settingsOverlayActive && settingsWindowVisible);
            }
            else
            {
                if (form.TopMost)
                {
                    form.TopMost = false;
                }

                if (form.Visible)
                {
                    form.Hide();
                }
            }
        }

        ApplySettingsWindowInputProtection(form);
        RecordOverlayLifecycleState(
            registration.Definition,
            settings,
            sessionAllowed,
            settingsPreview,
            desiredVisible: true,
            liveTelemetryAvailable: liveTelemetryAvailable);
    }

    private void ApplyEmergencyOverlayZOrder()
    {
        foreach (var definition in ManagedOverlayDefinitions)
        {
            ApplyManagedOverlayTopMost(definition);
        }

        if (!TryGetVisibleSettingsForm(out var settingsForm))
        {
            _settingsOverlayActive = false;
        }
        else
        {
            ApplySettingsWindowTopMost(settingsForm);
        }
    }

    private static Size? FlagsModelDrivenBaseSize(
        OverlaySettings settings,
        LiveTelemetrySnapshot snapshot)
    {
        var viewModel = FlagsOverlayViewModel.ForDisplay(snapshot, DateTimeOffset.UtcNow);
        if (viewModel.IsWaiting)
        {
            return null;
        }

        var displayedCount = viewModel.Flags.Count(flag => IsFlagCategoryEnabled(settings, flag.Category));
        return displayedCount > 0
            ? FlagsOverlaySizing.SizeForDisplayedFlagCount(displayedCount)
            : null;
    }

    private static bool IsFlagCategoryEnabled(OverlaySettings settings, FlagDisplayCategory category)
    {
        return category switch
        {
            FlagDisplayCategory.Green => settings.GetBooleanOption(OverlayOptionKeys.FlagsShowGreen, defaultValue: true),
            FlagDisplayCategory.Blue => settings.GetBooleanOption(OverlayOptionKeys.FlagsShowBlue, defaultValue: true),
            FlagDisplayCategory.Yellow => settings.GetBooleanOption(OverlayOptionKeys.FlagsShowYellow, defaultValue: true),
            FlagDisplayCategory.Critical => settings.GetBooleanOption(OverlayOptionKeys.FlagsShowCritical, defaultValue: true),
            FlagDisplayCategory.Finish => settings.GetBooleanOption(OverlayOptionKeys.FlagsShowFinish, defaultValue: true),
            _ => true
        };
    }

    // Fuel V2 is a sectioned/segmented metric contract. Its developer gate
    // therefore uses the same DesignV2 native body as browser/localhost even
    // when a developer has otherwise selected legacy renderers. The old
    // simple table flattens those sections and cannot honor Fuel's no-data
    // hidden policy.
    internal static bool ShouldUseDesignV2Renderer(
        bool useDesignV2LiveOverlays,
        DesignV2LiveOverlayKind kind,
        bool fuelV2OverlayEnabled)
    {
        return useDesignV2LiveOverlays
            || (kind == DesignV2LiveOverlayKind.FuelCalculator && fuelV2OverlayEnabled);
    }

    private void ReconcileSettingsOverlayActiveWithVisibility()
    {
        if (_settingsOverlayActive && !TryGetVisibleSettingsForm(out _))
        {
            _settingsOverlayActive = false;
        }
    }

    private void WireSettingsEmergencyZOrder(Form form)
    {
        if (ReferenceEquals(_settingsZOrderForm, form))
        {
            return;
        }

        _settingsZOrderForm = form;
        form.Activated += (_, _) =>
        {
            _settingsOverlayActive = true;
            RefreshRadarSettingsPreviewVisibility(applySettings: true);
            ApplyEmergencyOverlayZOrder();
        };
        form.Deactivate += (_, _) =>
        {
            _settingsOverlayActive = false;
            RefreshRadarSettingsPreviewVisibility(applySettings: true);
            ApplyEmergencyOverlayZOrder();
        };
        form.VisibleChanged += (_, _) =>
        {
            if (!form.Visible || form.IsDisposed)
            {
                _settingsOverlayActive = false;
            }

            RefreshRadarSettingsPreviewVisibility(applySettings: true);
            ApplyEmergencyOverlayZOrder();
        };
        form.FormClosed += (_, _) =>
        {
            _settingsOverlayActive = false;
            RefreshRadarSettingsPreviewVisibility(applySettings: true);
            ApplyEmergencyOverlayZOrder();
        };
    }

    private void ApplyManagedOverlayTopMost(OverlayDefinition definition)
    {
        if (_settings is null || !_forms.TryGetValue(definition.Id, out var form) || form.IsDisposed)
        {
            return;
        }

        var settings = _settings.GetOrAddOverlay(
            definition.Id,
            definition.DefaultWidth,
            definition.DefaultHeight,
            defaultEnabled: false,
            defaultOpacity: DefaultOverlayOpacity(definition));
        ApplySettingsWindowInputProtection(form);
        ApplyOverlayTopMost(settings, form, IsSettingsWindowActiveAndVisible());
        if (form is FlagsOverlayForm flags)
        {
            flags.SetSettingsOverlayActive(_settingsOverlayActive);
        }
        else if (form is DesignV2LiveOverlayForm designV2
            && string.Equals(definition.Id, FlagsOverlayDefinition.Definition.Id, StringComparison.Ordinal))
        {
            designV2.SetFlagsManagedState(true, _settingsOverlayActive);
        }
    }

    private void ApplyOverlayTopMost(OverlaySettings settings, Form form, bool settingsWindowActive)
    {
        var intersectsSettingsWindow = settingsWindowActive
            && TryGetVisibleSettingsForm(out var settingsForm)
            && !ReferenceEquals(form, settingsForm)
            && OverlayInputBounds(form).IntersectsWith(settingsForm.Bounds);
        var shouldBeTopMost = OverlayZOrderPolicy.ShouldManagedOverlayBeTopMost(
            settings,
            settingsWindowActive,
            intersectsSettingsWindow);
        if (form.TopMost != shouldBeTopMost)
        {
            form.TopMost = shouldBeTopMost;
        }
    }

    private void ApplySettingsWindowTopMost(Form settingsForm)
    {
        var shouldBeTopMost = OverlayZOrderPolicy.ShouldSettingsWindowBeTopMost(settingsForm.Visible);
        if (settingsForm.TopMost != shouldBeTopMost)
        {
            settingsForm.TopMost = shouldBeTopMost;
        }

        // Opening Settings activates and raises it once. Keep periodic z-order
        // reconciliation from pinning the main app above iRacing or Alt+Tab.
    }

    private void ApplySettingsWindowInputProtection(Form form, bool forceInputTransparent = false)
    {
        if (form is PersistentOverlayForm persistent)
        {
            var intrinsicallyTransparent = persistent.IsIntrinsicallyInputTransparentOverlay;
            var settingsWindowVisible = TryGetVisibleSettingsForm(out var settingsForm);
            var isSettingsWindow = ReferenceEquals(form, settingsForm);
            var intersectsSettingsWindow = settingsWindowVisible
                && !isSettingsWindow
                && OverlayInputBounds(form).IntersectsWith(settingsForm.Bounds);
            persistent.SetInputTransparentOverride(
                OverlayZOrderPolicy.ShouldOverlayBeInputTransparent(
                    intrinsicallyTransparent,
                    forceInputTransparent,
                    settingsWindowVisible,
                    isSettingsWindow,
                    intersectsSettingsWindow));
        }
    }

    private bool IsSettingsWindowActiveAndVisible()
    {
        return _settingsOverlayActive && TryGetVisibleSettingsForm(out _);
    }

    private static bool IsSettingsFormActiveAndVisible(Form form)
    {
        return !form.IsDisposed && form.Visible && form.ContainsFocus;
    }

    private bool ShouldProtectSettingsWindowInput(Form form)
    {
        var settingsWindowVisible = TryGetVisibleSettingsForm(out var settingsForm);
        return OverlayZOrderPolicy.ShouldProtectSettingsWindowInput(
            settingsWindowVisible,
            ReferenceEquals(form, settingsForm),
            settingsWindowVisible && OverlayInputBounds(form).IntersectsWith(settingsForm.Bounds));
    }

    private static Rectangle OverlayInputBounds(Form form)
    {
        var bounds = form.Bounds;
        if (form is DesignV2LiveOverlayForm overlay)
        {
            bounds.Height = overlay.DiagnosticSurfaceHeight;
        }

        return bounds;
    }

    private bool TryGetVisibleSettingsForm(out Form settingsForm)
    {
        if (_forms.TryGetValue(SettingsOverlayDefinition.Definition.Id, out var candidate)
            && !candidate.IsDisposed
            && candidate.Visible)
        {
            settingsForm = candidate;
            return true;
        }

        settingsForm = null!;
        return false;
    }

    private static Point CenteredDefaultLocation(OverlayDefinition definition)
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        return new Point(
            area.Left + Math.Max(0, (area.Width - definition.DefaultWidth) / 2),
            area.Top + Math.Max(0, (area.Height - definition.DefaultHeight) / 2));
    }

    private sealed record OverlayRegistration(
        OverlayDefinition Definition,
        Func<OverlaySettings, Form> Create,
        int DefaultX,
        int DefaultY);

    private sealed record NativeOverlayWindowDiagnostics(
        string Implementation,
        string? FormType,
        string? Renderer,
        string? BodyKind);
}
