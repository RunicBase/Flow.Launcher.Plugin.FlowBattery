$ErrorActionPreference = 'Stop'

$appDataFolder = [Environment]::GetFolderPath('ApplicationData')
$flowLauncherExe = Join-Path $env:LOCALAPPDATA 'FlowLauncher\Flow.Launcher.exe'

if (-not (Test-Path -LiteralPath $flowLauncherExe -PathType Leaf)) {
    throw 'Flow.Launcher.exe not found. Please install Flow Launcher first.'
}

$packagePath = & (Join-Path $PSScriptRoot 'release.ps1') -Configuration Debug
$pluginsPath = Join-Path $appDataFolder 'FlowLauncher\Plugins'
$pluginsDirectory = (New-Item -ItemType Directory -Path $pluginsPath -Force).FullName
$pluginDirectory = Join-Path $pluginsDirectory 'FlowBattery'

Stop-Process -Name 'Flow.Launcher' -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2

if (Test-Path -LiteralPath $pluginDirectory) {
    $installedPlugin = Get-Item -LiteralPath $pluginDirectory -Force
    if ($installedPlugin.Parent.FullName -ne $pluginsDirectory -or
        $installedPlugin.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
        throw "Unexpected plugin directory: $pluginDirectory"
    }
    Remove-Item -LiteralPath $installedPlugin.FullName -Recurse -Force
}

Expand-Archive -LiteralPath $packagePath -DestinationPath $pluginDirectory
Start-Process -FilePath $flowLauncherExe
