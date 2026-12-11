using System;
using System.Runtime.InteropServices;
using System.Threading;
using Flow.Launcher.Plugin.FlowBattery.Native;
using Windows.Devices.Power;
using Windows.System.Power;

namespace Flow.Launcher.Plugin.FlowBattery.Services;

public class BatteryService : IDisposable
{
    private const byte BatteryCharging = 0x08;
    private const byte NoSystemBattery = 0x80;
    private const byte UnknownBatteryFlags = 0xFF;

    private int _cachedPercentage = -1;
    private int _cachedPowerSavingStatus = -1;
    private volatile ChargingStatus _cachedChargingStatus;

    private IntPtr _batteryRegistrationHandle;
    private IntPtr _powerSavingRegistrationHandle;
    private bool _registrationAttempted;
    private bool _usesEnergySaverStatus;
    private bool _batteryStatusSubscribed;
    private bool _powerSupplyStatusSubscribed;
    private volatile bool _disposed;

    private readonly object _lock = new object();
    private readonly object _powerStateLock = new object();

    private readonly NativeMethods.PowerNotificationCallback _callback;
    private BatteryWarningState _warningState;

    internal event Action<BatteryWarning?> PowerStatusChanged;
    internal Action<string> LogRegistrationFailure { private get; set; }

    public BatteryService()
    {
        _callback = OnPowerSettingChanged;
    }

    public (int Percentage, bool? IsPowerSaving, ChargingStatus Charging) GetPowerStatus()
    {
        lock (_lock)
        {
            if (_disposed)
                return (-1, null, ChargingStatus.Unknown);

            StartMonitoring();

            int percentage = Volatile.Read(ref _cachedPercentage);
            int powerSavingStatus = Volatile.Read(ref _cachedPowerSavingStatus);
            ChargingStatus chargingStatus = _batteryStatusSubscribed && _powerSupplyStatusSubscribed
                ? _cachedChargingStatus
                : ChargingStatus.Unknown;

            bool needsLegacyPowerSavingStatus = !_usesEnergySaverStatus && powerSavingStatus == -1;
            if ((percentage == -1 || needsLegacyPowerSavingStatus || chargingStatus == ChargingStatus.Unknown) &&
                NativeMethods.GetSystemPowerStatus(out SystemPowerStatus status))
            {
                if (percentage == -1 && status.BatteryLifePercent <= 100)
                    percentage = status.BatteryLifePercent;

                if (needsLegacyPowerSavingStatus && status.SystemStatusFlag <= 1)
                    powerSavingStatus = status.SystemStatusFlag;

                if (chargingStatus == ChargingStatus.Unknown)
                    chargingStatus = GetChargingStatus(status);
            }

            return (percentage, powerSavingStatus == -1 ? null : powerSavingStatus == 1, chargingStatus);
        }
    }

    internal void ConfigureWarnings(int? lowThreshold, int? highThreshold)
    {
        bool startMonitoring;
        lock (_powerStateLock)
        {
            startMonitoring = _warningState == null && (lowThreshold.HasValue || highThreshold.HasValue);
            if (startMonitoring)
            {
                _warningState = new BatteryWarningState();
                _warningState.Observe(_cachedPercentage, _cachedChargingStatus);
            }

            _warningState?.Configure(lowThreshold, highThreshold);
        }

        if (startMonitoring)
        {
            lock (_lock)
            {
                if (!_disposed)
                    StartMonitoring();
            }
        }
    }

    internal bool CompleteWarning(BatteryWarning warning, bool show)
    {
        lock (_powerStateLock)
            return _warningState?.CompleteWarning(warning, show) == true;
    }

    private void StartMonitoring()
    {
        if (_registrationAttempted)
            return;

        _registrationAttempted = true;
        _batteryRegistrationHandle = RegisterNotification(
            NativeMethods.BatteryPercentageRemaining, nameof(NativeMethods.BatteryPercentageRemaining));

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100))
        {
            _powerSavingRegistrationHandle = RegisterNotification(
                NativeMethods.EnergySaverStatus, nameof(NativeMethods.EnergySaverStatus));
            _usesEnergySaverStatus = _powerSavingRegistrationHandle != IntPtr.Zero;
        }

        if (!_usesEnergySaverStatus)
            _powerSavingRegistrationHandle = RegisterNotification(
                NativeMethods.PowerSavingStatus, nameof(NativeMethods.PowerSavingStatus));

        RegisterChargingNotifications();
    }

    public int? ReadBatteryHealthPercentage()
    {
        try
        {
            BatteryReport report = Battery.AggregateBattery.GetReport();
            int? designCapacity = report.DesignCapacityInMilliwattHours;
            int? fullChargeCapacity = report.FullChargeCapacityInMilliwattHours;

            if (designCapacity is not > 0 || fullChargeCapacity is not > 0)
                return null;

            double health = 100.0 * fullChargeCapacity.Value / designCapacity.Value;
            return (int)Math.Round(Math.Min(health, 100.0), MidpointRounding.AwayFromZero);
        }
        catch (COMException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private IntPtr RegisterNotification(Guid settingGuid, string settingName)
    {
        var parameters = new NativeMethods.DeviceNotifySubscribeParameters
        {
            Callback = _callback,
            Context = IntPtr.Zero
        };

        uint result = NativeMethods.PowerSettingRegisterNotification(
            ref settingGuid,
            NativeMethods.DeviceNotifyCallback,
            ref parameters,
            out IntPtr handle);

        if (result == 0)
            return handle;

        LogRegistrationFailure?.Invoke($"Could not register {settingName} (Windows error {result}).");
        return IntPtr.Zero;
    }

    private uint OnPowerSettingChanged(
        IntPtr context,
        uint type,
        IntPtr setting)
    {
        if (_disposed || type != NativeMethods.PowerSettingChange ||
            setting == IntPtr.Zero)
            return 0;

        var notification =
            Marshal.PtrToStructure<NativeMethods.PowerBroadcastSetting>(
                setting);

        if (notification.DataLength != sizeof(uint))
            return 0;

        int offset =
            Marshal.SizeOf<NativeMethods.PowerBroadcastSetting>();

        int value = Marshal.ReadInt32(setting, offset);

        if (notification.PowerSetting == NativeMethods.BatteryPercentageRemaining)
            UpdateBatteryPercentage(value is >= 0 and <= 100 ? value : -1);
        else if (notification.PowerSetting == NativeMethods.PowerSavingStatus)
            UpdateCachedValue(ref _cachedPowerSavingStatus, value is 0 or 1 ? value : -1);
        else if (notification.PowerSetting == NativeMethods.EnergySaverStatus)
            UpdateCachedValue(ref _cachedPowerSavingStatus, (NativeMethods.EnergySaverState)value switch
            {
                NativeMethods.EnergySaverState.Off => 0,
                NativeMethods.EnergySaverState.Standard or NativeMethods.EnergySaverState.HighSavings => 1,
                _ => -1,
            });

        return 0;
    }

    private void UpdateBatteryPercentage(int percentage)
    {
        BatteryWarning? warning;
        lock (_powerStateLock)
        {
            if (_cachedPercentage == percentage)
                return;

            Volatile.Write(ref _cachedPercentage, percentage);
            warning = _warningState?.Observe(percentage, _cachedChargingStatus);
        }

        PowerStatusChanged?.Invoke(warning);
    }

    private void UpdateCachedValue(ref int cache, int value)
    {
        if (Interlocked.Exchange(ref cache, value) != value)
            PowerStatusChanged?.Invoke(null);
    }

    private void RegisterChargingNotifications()
    {
        string eventName = nameof(PowerManager.BatteryStatusChanged);
        try
        {
            PowerManager.BatteryStatusChanged += OnChargingStatusChanged;
            _batteryStatusSubscribed = true;
            eventName = nameof(PowerManager.PowerSupplyStatusChanged);
            PowerManager.PowerSupplyStatusChanged += OnChargingStatusChanged;
            _powerSupplyStatusSubscribed = true;
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException)
        {
            LogRegistrationFailure?.Invoke($"Could not register {eventName} (HRESULT 0x{exception.HResult:X8}).");
            return;
        }

        RefreshChargingStatus();
    }

    private void OnChargingStatusChanged(object sender, object args) => RefreshChargingStatus();

    private void RefreshChargingStatus()
    {
        bool chargingChanged;
        BatteryWarning? warning;
        lock (_powerStateLock)
        {
            if (_disposed)
                return;

            var chargingStatus = NativeMethods.GetSystemPowerStatus(out SystemPowerStatus status)
                ? GetChargingStatus(status)
                : ChargingStatus.Unknown;
            chargingChanged = chargingStatus != _cachedChargingStatus;
            _cachedChargingStatus = chargingStatus;

            warning = _warningState?.Observe(
                status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : _cachedPercentage,
                chargingStatus);
        }

        if (chargingChanged || warning.HasValue)
            PowerStatusChanged?.Invoke(warning);
    }

    private static ChargingStatus GetChargingStatus(SystemPowerStatus status)
    {
        if (status.BatteryFlag == UnknownBatteryFlags)
            return ChargingStatus.Unknown;

        if ((status.BatteryFlag & NoSystemBattery) != 0)
            return ChargingStatus.NoBattery;

        return status.ACLineStatus switch
        {
            0 => ChargingStatus.Discharging,
            1 when (status.BatteryFlag & BatteryCharging) != 0 => ChargingStatus.Charging,
            1 => ChargingStatus.PluggedInNotCharging,
            _ => ChargingStatus.Unknown,
        };
    }

    private void UnregisterChargingNotifications()
    {
        try
        {
            if (_powerSupplyStatusSubscribed)
            {
                PowerManager.PowerSupplyStatusChanged -= OnChargingStatusChanged;
                _powerSupplyStatusSubscribed = false;
            }
        }
        finally
        {
            if (_batteryStatusSubscribed)
            {
                PowerManager.BatteryStatusChanged -= OnChargingStatusChanged;
                _batteryStatusSubscribed = false;
            }
        }
    }

    private static uint UnregisterNotification(ref IntPtr handle)
    {
        if (handle == IntPtr.Zero)
            return 0;

        uint result = NativeMethods.PowerSettingUnregisterNotification(handle);
        if (result == 0)
            handle = IntPtr.Zero;
        return result;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;

            uint batteryResult = UnregisterNotification(ref _batteryRegistrationHandle);
            uint powerSavingResult = UnregisterNotification(ref _powerSavingRegistrationHandle);
            UnregisterChargingNotifications();
            if (batteryResult != 0 || powerSavingResult != 0)
                throw new InvalidOperationException(
                    $"Power notification unregistration failed (battery: {batteryResult}, power saving: {powerSavingResult}).");
        }
    }
}
