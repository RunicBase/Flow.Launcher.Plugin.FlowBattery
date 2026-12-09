FlowBattery
===========

A plugin for [Flow Launcher](https://github.com/Flow-Launcher/Flow.Launcher) that provides quick access to Windows battery information.

## ✨ Features

- Current battery percentage, power source, and charging status
- Battery health as a percentage of the battery's original design capacity
- Current Windows Energy Saver status
- Direct access to Windows battery settings

## ⌨️ Usage

Enter the following command in Flow Launcher to see the battery overview.

    bat

Select **Energy saver** or **Open battery settings**, then press **Enter** to open Windows battery settings.

## ⚙️ How it works

On the first `bat` query, FlowBattery subscribes to Windows notifications for battery level, energy saver, battery status, and power supply. The notifications keep an in-memory cache up to date. When a value is unavailable in the cache, FlowBattery queries Windows for the current state.

The battery overview refreshes when a displayed value changes while its query is active and the Flow Launcher window is visible. If Flow Launcher preserves the query when the window is hidden, the overview picks up pending changes when reopened.

FlowBattery reads battery health once when the plugin loads. It compares the current full charge capacity with the design capacity and reuses the result for subsequent queries.

## 🌍 Languages

The plugin follows the language selected in Flow Launcher.

**Supported languages** are Brazilian Portuguese, Dutch, English, French, German, Simplified Chinese, Spanish, Turkish, and Ukrainian. Unsupported languages fall back to English.

Some translations were created with **AI assistance**. Suggestions for improvement are welcome.

## 📄 License

This project is licensed under the MIT License. See the [LICENSE](LICENSE) file for details.
