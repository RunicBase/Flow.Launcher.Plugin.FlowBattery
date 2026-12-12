FlowBattery
===========

A plugin for [Flow Launcher](https://github.com/Flow-Launcher/Flow.Launcher) that provides quick access to Windows battery information.

<img src=".github/screenshots/overview.png" alt="FlowBattery overview" width="600">

## ✨ Features

- Current battery percentage, power source, and charging status
- Battery health as a percentage of the battery's original design capacity
- Current Windows Energy Saver status
- Direct access to Windows battery settings
- Optional low-battery and high-charge notifications

## ⌨️ Usage

Enter the following command in Flow Launcher to see the battery overview.

    bat

Select **Energy saver** or **Open battery settings**, then press **Enter** to open Windows battery settings.

### Battery notifications

Open **Settings → Plugins → FlowBattery** to enable either notification and choose its threshold.

| Notification | Threshold range | Default threshold |
| --- | --- | --- |
| Low battery while discharging | 5–50% | 20% |
| High battery level while charging | 50–100% | 80% |

Both notifications are off by default. Changes are saved and take effect immediately. With a notification enabled, FlowBattery alerts once per charging or discharging session when the battery crosses the threshold. Current battery levels are used as the starting point when monitoring starts or a threshold is changed. Notifications work with the search window closed as long as Flow Launcher is running and FlowBattery is enabled.

## ⚙️ How it works

FlowBattery subscribes to Windows notifications for battery level, energy saver, battery status, and power supply on the first `bat` query or when an alert is enabled, whichever comes first. If an alert is already enabled at startup, monitoring starts when the plugin loads. The same subscriptions serve the battery overview and alerts and stay active until the plugin unloads. The notifications keep an in-memory cache up to date. When a value is unavailable in the cache, FlowBattery queries Windows for the current state.

The battery overview refreshes when a displayed value changes while its query is active and the Flow Launcher window is visible. If Flow Launcher preserves the query when the window is hidden, the overview picks up pending changes when reopened.

FlowBattery reads battery health once when the plugin loads. It compares the current full charge capacity with the design capacity and reuses the result for subsequent queries.

## 🌍 Languages

The plugin follows the language selected in Flow Launcher.

**Supported languages** are Brazilian Portuguese, Dutch, English, European Portuguese, French, German, Italian, Japanese, Korean, Polish, Russian, Simplified Chinese, Slovak, Spanish, Turkish, and Ukrainian. Unsupported languages fall back to English.

Some translations were created with **AI assistance**. Suggestions for improvement are welcome.

## 📄 License

This project is licensed under the MIT License. See the [LICENSE](LICENSE) file for details.
