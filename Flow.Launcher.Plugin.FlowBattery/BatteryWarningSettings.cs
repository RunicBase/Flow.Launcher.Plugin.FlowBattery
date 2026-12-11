namespace Flow.Launcher.Plugin.FlowBattery;

public sealed class BatteryWarningSettings
{
    private int _lowThreshold = 20;
    private int _highThreshold = 80;

    public bool LowEnabled { get; set; }
    public bool HighEnabled { get; set; }

    public int LowThreshold
    {
        get => _lowThreshold;
        set => _lowThreshold = System.Math.Clamp(value, 5, 50);
    }

    public int HighThreshold
    {
        get => _highThreshold;
        set => _highThreshold = System.Math.Clamp(value, 50, 100);
    }
}
