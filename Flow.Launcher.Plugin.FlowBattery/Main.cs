using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Flow.Launcher.Plugin;
using Flow.Launcher.Plugin.FlowBattery.Services;
using Flow.Launcher.Plugin.FlowBattery.Views;

namespace Flow.Launcher.Plugin.FlowBattery
{
    public class FlowBattery : IAsyncPlugin, IPluginI18n, IResultUpdated, ISettingProvider, IDisposable
    {
        private const string TranslationPrefix = "flowlauncher_plugin_flowbattery_";
        private const string BatterySaverSettingsUri = "ms-settings:batterysaver-settings";
        private const string IconFontFamily = "/Resources/#Segoe Fluent Icons";

        private static readonly GlyphInfo BatteryHealthGlyph = new GlyphInfo(IconFontFamily, "\uE95E");
        private static readonly GlyphInfo PowerSavingGlyph = new GlyphInfo(IconFontFamily, "\uE8BE");
        private static readonly GlyphInfo BatterySettingsGlyph = new GlyphInfo(IconFontFamily, "\uE713");

        // Segoe Fluent Icons, ordered from 0% through 100%.
        private static readonly string[] BatteryGlyphs =
        [
            "\uE850", "\uE851", "\uE852", "\uE853", "\uE854", "\uE855",
            "\uE856", "\uE857", "\uE858", "\uE859", "\uE83F"
        ];

        private static readonly string[] ChargingBatteryGlyphs =
        [
            "\uE85A", "\uE85B", "\uE85C", "\uE85D", "\uE85E", "\uE85F",
            "\uE860", "\uE861", "\uE862", "\uE83E", "\uEA93"
        ];

        private static readonly string[] BatterySaverGlyphs =
        [
            "\uE863", "\uE864", "\uE865", "\uE866", "\uE867", "\uE868",
            "\uE869", "\uE86A", "\uE86B", "\uEA94", "\uEA95"
        ];

        private readonly BatteryService _batteryService = new BatteryService();
        private readonly object _resultsLock = new object();
        private readonly Func<ActionContext, bool> _openPowerSavingSettings;
        private readonly Func<ActionContext, bool> _openBatterySettings;
        private IPublicAPI _api;
        private PluginMetadata _metadata;
        private BatteryWarningSettings _warningSettings;
        private int? _batteryHealthPercentage;
        private Query _activeQuery;
        private CancellationToken _activeToken;
        private (int Percentage, bool? IsPowerSaving, ChargingStatus Charging) _shownStatus;
        private long _statusRevision;
        private long _shownRevision;
        private bool _windowVisible;
        private bool _updateQueued;
        private bool _disposed;

        public event ResultUpdatedEventHandler ResultsUpdated;

        public FlowBattery()
        {
            _openPowerSavingSettings = _ => OpenWindowsSettings(BatterySaverSettingsUri, "open_power_saving_settings");
            _openBatterySettings = _ => OpenWindowsSettings(BatterySaverSettingsUri, "open_battery_settings");
        }

        public Task InitAsync(PluginInitContext context)
        {
            lock (_resultsLock)
            {
                if (_disposed)
                    return Task.CompletedTask;

                _api = context.API;
                _metadata = context.CurrentPluginMetadata;
                _warningSettings = _api.LoadSettingJsonStorage<BatteryWarningSettings>();
                _batteryHealthPercentage = _batteryService.ReadBatteryHealthPercentage();
                _api.VisibilityChanged += OnVisibilityChanged;
                _windowVisible = _api.IsMainWindowVisible();
                _batteryService.PowerStatusChanged += OnPowerStatusChanged;
                _batteryService.LogRegistrationFailure = message =>
                    _api.LogWarn(nameof(FlowBattery), message);
            }

            ApplyWarningSettings();
            return Task.CompletedTask;
        }

        public Control CreateSettingPanel() => new BatteryWarningSettingsControl(
            _warningSettings, ApplyWarningSettings, _api.SaveSettingJsonStorage<BatteryWarningSettings>);

        private void ApplyWarningSettings()
        {
            _batteryService.ConfigureWarnings(
                _warningSettings.LowEnabled ? _warningSettings.LowThreshold : null,
                _warningSettings.HighEnabled ? _warningSettings.HighThreshold : null);
        }

        public string GetTranslatedPluginTitle() => Translate("title");

        public string GetTranslatedPluginDescription() => Translate("description");

        private string Translate(string key) => _api.GetTranslation(TranslationPrefix + key);

        public Task<List<Result>> QueryAsync(Query query, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            long revision;
            lock (_resultsLock)
                revision = _statusRevision;

            var status = _batteryService.GetPowerStatus();
            token.ThrowIfCancellationRequested();
            var results = CreateResults(status);

            lock (_resultsLock)
            {
                token.ThrowIfCancellationRequested();
                if (!_disposed)
                {
                    _activeQuery = string.IsNullOrEmpty(query.ActionKeyword) ? null : query;
                    _activeToken = token;
                    _shownStatus = status;
                    _shownRevision = revision;
                    QueueUpdateIfNeeded();
                }
            }

            return Task.FromResult(results);
        }

        private void OnVisibilityChanged(object sender, VisibilityChangedEventArgs args)
        {
            lock (_resultsLock)
            {
                _windowVisible = args.IsVisible;
                QueueUpdateIfNeeded();
            }
        }

        private void OnPowerStatusChanged(BatteryWarning? warning)
        {
            lock (_resultsLock)
            {
                if (_disposed)
                    return;

                _statusRevision++;
                QueueUpdateIfNeeded();
            }

            if (warning is BatteryWarning notification)
            {
                if (Application.Current?.Dispatcher is { } dispatcher)
                    dispatcher.InvokeAsync(() => ShowBatteryWarning(notification));
                else
                    _batteryService.CompleteWarning(notification, show: false);
            }
        }

        private void ShowBatteryWarning(BatteryWarning warning)
        {
            bool show;
            lock (_resultsLock)
                show = !_disposed && !_metadata.Disabled;

            if (_batteryService.CompleteWarning(warning, show))
            {
                _api.ShowMsg(
                    Translate(warning.IsLow ? "low_warning_title" : "high_warning_title"),
                    string.Format(Translate("battery_level"), warning.Percentage));
            }
        }

        private bool CanUpdateResults() =>
            !_disposed && _windowVisible && _activeQuery != null && !_activeToken.IsCancellationRequested;

        private void QueueUpdateIfNeeded()
        {
            if (!_updateQueued && CanUpdateResults() && _shownRevision != _statusRevision && ResultsUpdated != null)
            {
                _updateQueued = ThreadPool.UnsafeQueueUserWorkItem(
                    static plugin => plugin.PublishPendingResults(), this, preferLocal: false);
            }
        }

        private void PublishPendingResults()
        {
            try
            {
                while (true)
                {
                    Query query;
                    CancellationToken token;
                    long revision;
                    lock (_resultsLock)
                    {
                        if (!CanUpdateResults() || _shownRevision == _statusRevision || !_api.IsMainWindowVisible())
                        {
                            _updateQueued = false;
                            return;
                        }

                        query = _activeQuery;
                        token = _activeToken;
                        revision = _statusRevision;
                    }

                    // Power events can enter the results lock while the service is registering.
                    var status = _batteryService.GetPowerStatus();
                    lock (_resultsLock)
                    {
                        if (!CanUpdateResults() || !ReferenceEquals(query, _activeQuery) || token != _activeToken ||
                            revision != _statusRevision || !_api.IsMainWindowVisible())
                            continue;

                        if (status != _shownStatus && ResultsUpdated is { } publish)
                        {
                            var results = CreateResults(status);
                            if (token.IsCancellationRequested || !_api.IsMainWindowVisible())
                                continue;

                            publish(this, new ResultUpdatedEventArgs { Results = results, Query = query, Token = token });
                            _shownStatus = status;
                        }

                        _shownRevision = revision;
                    }
                }
            }
            catch (Exception exception)
            {
                lock (_resultsLock)
                    _updateQueued = false;

                _api.LogException(nameof(FlowBattery), "Could not update battery results.", exception);
            }
        }

        private List<Result> CreateResults((int Percentage, bool? IsPowerSaving, ChargingStatus Charging) status)
        {
            var (percentage, isPowerSaving, chargingStatus) = status;

            var results = new List<Result>
            {
                new Result
                {
                    Title = percentage == -1
                        ? _api.GetTranslation(TranslationPrefix + "battery_level_unavailable")
                        : string.Format(_api.GetTranslation(TranslationPrefix + "battery_level"), percentage),
                    SubTitle = _api.GetTranslation(chargingStatus switch
                    {
                        ChargingStatus.Discharging => TranslationPrefix + "battery_status_discharging",
                        ChargingStatus.Charging => TranslationPrefix + "battery_status_charging",
                        ChargingStatus.PluggedInNotCharging => TranslationPrefix + "battery_status_not_charging",
                        ChargingStatus.NoBattery => TranslationPrefix + "battery_status_no_battery",
                        _ => TranslationPrefix + "battery_status_unavailable",
                    }),
                    Glyph = new GlyphInfo(
                        FontFamily: IconFontFamily,
                        Glyph: GetBatteryGlyph(percentage, isPowerSaving, chargingStatus)),
                },
                new Result
                {
                    Title = _batteryHealthPercentage is int health
                        ? string.Format(_api.GetTranslation(TranslationPrefix + "battery_health"), health)
                        : _api.GetTranslation(TranslationPrefix + "battery_health_unavailable"),
                    SubTitle = _api.GetTranslation(TranslationPrefix + "battery_health_description"),
                    Glyph = BatteryHealthGlyph,
                },
                new Result
                {
                    Title = _api.GetTranslation(isPowerSaving switch
                    {
                        true => TranslationPrefix + "power_saving_on",
                        false => TranslationPrefix + "power_saving_off",
                        null => TranslationPrefix + "power_saving_unavailable",
                    }),
                    SubTitle = _api.GetTranslation(TranslationPrefix + "power_saving_description"),
                    Glyph = PowerSavingGlyph,
                    Action = _openPowerSavingSettings,
                },
                new Result
                {
                    Title = _api.GetTranslation(TranslationPrefix + "open_battery_settings"),
                    SubTitle = _api.GetTranslation(TranslationPrefix + "open_battery_settings_description"),
                    Glyph = BatterySettingsGlyph,
                    Action = _openBatterySettings,
                }
            };

            for (int index = 0; index < results.Count; index++)
            {
                Result result = results[index];
                result.Score = results.Count - 1 - index;
                result.AddSelectedCount = false;
            }

            return results;
        }

        private static string GetBatteryGlyph(int percentage, bool? isPowerSaving, ChargingStatus chargingStatus)
        {
            if (percentage is < 0 or > 100 || chargingStatus == ChargingStatus.NoBattery)
                return "\uE996"; // BatteryUnknown

            var glyphs = chargingStatus switch
            {
                ChargingStatus.Charging => ChargingBatteryGlyphs,
                _ when isPowerSaving is true => BatterySaverGlyphs,
                _ => BatteryGlyphs,
            };

            return glyphs[percentage / 10];
        }

        private bool OpenWindowsSettings(string uri, string titleKey)
        {
            try
            {
                using var settingsProcess = Process.Start(new ProcessStartInfo
                {
                    FileName = uri,
                    UseShellExecute = true,
                });
                return true;
            }
            catch (Win32Exception exception)
            {
                _api.LogWarn(nameof(FlowBattery), exception.Message, nameof(OpenWindowsSettings));
                _api.ShowMsgError(Translate(titleKey), Translate(titleKey + "_error"));
                return false;
            }
        }

        public void Dispose()
        {
            lock (_resultsLock)
            {
                if (_disposed)
                    return;

                _disposed = true;
                _activeQuery = null;
                if (_api != null)
                    _api.VisibilityChanged -= OnVisibilityChanged;
                _batteryService.PowerStatusChanged -= OnPowerStatusChanged;
                ResultsUpdated = null;
            }

            _batteryService.Dispose();
        }
    }
}
