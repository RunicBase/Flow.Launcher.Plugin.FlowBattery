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
    private readonly object _chargingStatusLock = new object();

    private readonly NativeMethods.PowerNotificationCallback _callback;

    internal event Action PowerStatusChanged;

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

            if (!_registrationAttempted)
            {
                _registrationAttempted = true;
                _batteryRegistrationHandle = RegisterNotification(NativeMethods.BatteryPercentageRemaining);

                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100))
                {
                    _powerSavingRegistrationHandle = RegisterNotification(NativeMethods.EnergySaverStatus);
                    _usesEnergySaverStatus = _powerSavingRegistrationHandle != IntPtr.Zero;
                }

                if (!_usesEnergySaverStatus)
                    _powerSavingRegistrationHandle = RegisterNotification(NativeMethods.PowerSavingStatus);

                RegisterChargingNotifications();
            }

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

    private IntPtr RegisterNotification(Guid settingGuid)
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

        return result == 0 ? handle : IntPtr.Zero;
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
            UpdateCachedValue(ref _cachedPercentage, value is >= 0 and <= 100 ? value : -1);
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

    private void UpdateCachedValue(ref int cache, int value)
    {
        if (Interlocked.Exchange(ref cache, value) != value)
            PowerStatusChanged?.Invoke();
    }

    private void RegisterChargingNotifications()
    {
        try
        {
            PowerManager.BatteryStatusChanged += OnChargingStatusChanged;
            _batteryStatusSubscribed = true;
            PowerManager.PowerSupplyStatusChanged += OnChargingStatusChanged;
            _powerSupplyStatusSubscribed = true;
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException)
        {
            return;
        }

        RefreshChargingStatus();
    }

    private void OnChargingStatusChanged(object sender, object args) => RefreshChargingStatus();

    private void RefreshChargingStatus()
    {
        lock (_chargingStatusLock)
        {
            if (_disposed)
                return;

            var chargingStatus = NativeMethods.GetSystemPowerStatus(out SystemPowerStatus status)
                ? GetChargingStatus(status)
                : ChargingStatus.Unknown;
            if (chargingStatus == _cachedChargingStatus)
                return;

            _cachedChargingStatus = chargingStatus;
        }

        PowerStatusChanged?.Invoke();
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
