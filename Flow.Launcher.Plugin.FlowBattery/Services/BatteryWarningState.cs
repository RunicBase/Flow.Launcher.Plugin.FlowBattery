namespace Flow.Launcher.Plugin.FlowBattery.Services;

internal readonly record struct BatteryWarning(bool IsLow, int Percentage, int Threshold, long Id);

internal sealed class BatteryWarningState
{
    private int? _lowThreshold;
    private int? _highThreshold;
    private bool? _onBattery;
    private bool _notified;
    private BatteryWarning? _pendingWarning;
    private long _warningId;
    private int _percentage = -1;
    private ChargingStatus _charging;
    private bool _awaitingFullCharge;

    public void Configure(int? lowThreshold, int? highThreshold)
    {
        if (_highThreshold != highThreshold)
            _awaitingFullCharge = false;

        if (_pendingWarning is BatteryWarning pending &&
            pending.Threshold != (pending.IsLow ? lowThreshold : highThreshold))
            _pendingWarning = null;

        _lowThreshold = lowThreshold;
        _highThreshold = highThreshold;
    }

    public bool CompleteWarning(BatteryWarning warning, bool show)
    {
        if (_pendingWarning != warning)
            return false;

        _pendingWarning = null;
        _notified = show;
        return show;
    }

    public BatteryWarning? Observe(int percentage, ChargingStatus charging)
    {
        if (charging is ChargingStatus.Unknown or ChargingStatus.NoBattery)
        {
            _percentage = -1;
            _charging = charging;
            _awaitingFullCharge = false;
            if (charging == ChargingStatus.NoBattery)
            {
                _onBattery = null;
                _pendingWarning = null;
            }
            return null;
        }

        int previous = _percentage;
        ChargingStatus previousCharging = _charging;
        _percentage = percentage;
        _charging = charging;

        bool onBattery = charging == ChargingStatus.Discharging;
        if (_onBattery != onBattery)
        {
            _onBattery = onBattery;
            _notified = false;
            _pendingWarning = null;
            _awaitingFullCharge = false;
            return null;
        }

        if (_notified || _pendingWarning.HasValue || previous < 0 || percentage < 0)
        {
            _awaitingFullCharge = false;
            return null;
        }

        if (onBattery)
        {
            if (_lowThreshold is int low && previous > low && percentage <= low)
                return _pendingWarning = new BatteryWarning(true, percentage, low, ++_warningId);
            return null;
        }

        bool chargingOrFinishing = charging == ChargingStatus.Charging ||
            previousCharging == ChargingStatus.Charging || (_awaitingFullCharge && percentage == 100);

        // Windows can stop reporting Charging just before the final 100% sample.
        if (charging == ChargingStatus.Charging)
            _awaitingFullCharge = false;
        else if (previousCharging == ChargingStatus.Charging)
            _awaitingFullCharge = _highThreshold == 100;

        if (chargingOrFinishing && _highThreshold is int high && previous < high && percentage >= high)
            return _pendingWarning = new BatteryWarning(false, percentage, high, ++_warningId);
        return null;
    }
}
