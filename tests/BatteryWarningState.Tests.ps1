# Run with PowerShell 7 after building the plugin in Release configuration.
$ErrorActionPreference = 'Stop'
$dll = Join-Path $PSScriptRoot '../Flow.Launcher.Plugin.FlowBattery/bin/Release/Flow.Launcher.Plugin.FlowBattery.dll'
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll))
$stateType = $assembly.GetType('Flow.Launcher.Plugin.FlowBattery.Services.BatteryWarningState', $true)
$status = $assembly.GetType('Flow.Launcher.Plugin.FlowBattery.Services.ChargingStatus', $true)

function Test-ChargeStop([int]$threshold, [int]$chargingLevel, [int[]]$stoppedLevels, [int]$expected = -1) {
    $state = [Activator]::CreateInstance($stateType)
    $state.Configure($null, $threshold)
    $case = "Threshold $threshold, charging $chargingLevel, stopped [$stoppedLevels]"
    if ($null -ne $state.Observe($chargingLevel, $status::Charging)) {
        throw "$case - unexpected initial warning"
    }

    foreach ($level in $stoppedLevels) {
        $warning = $state.Observe($level, $status::PluggedInNotCharging)
        if ($level -eq $expected) {
            if ($null -eq $warning -or $warning.IsLow -or $warning.Threshold -ne $threshold -or
                $warning.Percentage -ne $level -or !$state.CompleteWarning($warning, $true)) {
                throw "$case - missing or incorrect warning at $level"
            }
            $expected = -1
        } elseif ($null -ne $warning) {
            throw "$case - unexpected warning at $level"
        }
    }
    if ($expected -ne -1) { throw "$case - expected level $expected was never tested" }
}

foreach ($target in 50..100) {
    $start = $target - 3
    $first = $target - 2
    $last = $target - 1
    $jump = [Math]::Min(100, $target + 1)

    # Delayed updates, repeated samples, a jump and a correction after delivery.
    Test-ChargeStop $target $first @($first, $last, $target) $target
    Test-ChargeStop $target $start @($start, $first, $first, $last, $target, $last, $target) $target
    Test-ChargeStop $target $start @($first, $last, $jump) $jump

    # A limit below the threshold or a downward correction must not cause a warning.
    Test-ChargeStop $target $start @($start, $first, $last, $last)
    Test-ChargeStop $target $start @($start, $first, $last, $first, $last, $target)
    Test-ChargeStop $target $last @($first, $last, $target)
}
'Charge-stop regression tests passed for all 51 thresholds.'
