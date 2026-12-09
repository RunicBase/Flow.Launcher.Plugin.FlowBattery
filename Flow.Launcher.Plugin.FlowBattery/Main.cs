using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using Flow.Launcher.Plugin;
using Flow.Launcher.Plugin.FlowBattery.Services;

namespace Flow.Launcher.Plugin.FlowBattery
{
    public class FlowBattery : IPlugin, IPluginI18n, IDisposable
    {
        private const string TranslationPrefix = "flowlauncher_plugin_flowbattery_";
        private const string BatterySaverSettingsUri = "ms-settings:batterysaver-settings";

        private readonly BatteryService _batteryService = new BatteryService();
        private IPublicAPI _api;
        private int? _batteryHealthPercentage;

        public void Init(PluginInitContext context)
        {
            _api = context.API;
            _batteryHealthPercentage = _batteryService.ReadBatteryHealthPercentage();
        }

        public string GetTranslatedPluginTitle() => Translate("title");

        public string GetTranslatedPluginDescription() => Translate("description");

        private string Translate(string key) => _api.GetTranslation(TranslationPrefix + key);

        public List<Result> Query(Query query)
        {
            var (percentage, isPowerSaving, chargingStatus) = _batteryService.GetPowerStatus();

            var results = new List<Result>
            {
                new Result
                {
                    Title = percentage == -1
                        ? Translate("battery_level_unavailable")
                        : string.Format(Translate("battery_level"), percentage),
                    SubTitle = Translate(chargingStatus switch
                    {
                        ChargingStatus.Discharging => "battery_status_discharging",
                        ChargingStatus.Charging => "battery_status_charging",
                        ChargingStatus.PluggedInNotCharging => "battery_status_not_charging",
                        ChargingStatus.NoBattery => "battery_status_no_battery",
                        _ => "battery_status_unavailable",
                    }),
                    Glyph = new GlyphInfo(
                        FontFamily: "/Resources/#Segoe Fluent Icons",
                        Glyph: "\uE83F"),
                },
                new Result
                {
                    Title = _batteryHealthPercentage is int health
                        ? string.Format(Translate("battery_health"), health)
                        : Translate("battery_health_unavailable"),
                    SubTitle = Translate("battery_health_description"),
                    Glyph = new GlyphInfo(
                        FontFamily: "/Resources/#Segoe Fluent Icons",
                        Glyph: "\uE95E"),
                },
                new Result
                {
                    Title = Translate(isPowerSaving switch
                    {
                        true => "power_saving_on",
                        false => "power_saving_off",
                        null => "power_saving_unavailable",
                    }),
                    SubTitle = Translate("power_saving_description"),
                    Glyph = new GlyphInfo(
                        FontFamily: "/Resources/#Segoe Fluent Icons",
                        Glyph: "\uE8BE"),
                    Action = _ => OpenWindowsSettings(BatterySaverSettingsUri, "open_power_saving_settings"),
                },
                new Result
                {
                    Title = Translate("open_battery_settings"),
                    SubTitle = Translate("open_battery_settings_description"),
                    Glyph = new GlyphInfo(
                        FontFamily: "/Resources/#Segoe Fluent Icons",
                        Glyph: "\uE713"),
                    Action = _ => OpenWindowsSettings(BatterySaverSettingsUri, "open_battery_settings"),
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
            _batteryService.Dispose();
        }
    }
}
