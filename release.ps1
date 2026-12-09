param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$projectDirectory = Join-Path $PSScriptRoot 'Flow.Launcher.Plugin.FlowBattery'
$projectFile = Join-Path $projectDirectory 'Flow.Launcher.Plugin.FlowBattery.csproj'
$outputPath = Join-Path $projectDirectory 'bin'
if ($Configuration -eq 'Debug') {
    $outputPath = Join-Path $outputPath 'Debug'
}
$outputDirectory = (New-Item -ItemType Directory -Path $outputPath -Force).FullName
$packageName = 'Flow.Launcher.Plugin.FlowBattery.zip'
$packagePath = Join-Path $outputDirectory $packageName
$hostAssemblies = @(
    'Microsoft.Windows.SDK.NET.dll'
    'WinRT.Runtime.dll'
    'JetBrains.Annotations.dll'
)
$stagingName = 'release-' + [Guid]::NewGuid().ToString('N')
$stagingDirectory = (New-Item -ItemType Directory -Path (Join-Path $outputDirectory $stagingName)).FullName

try {
    $publishDirectory = Join-Path $stagingDirectory 'publish'
    dotnet publish $projectFile -c $Configuration --no-self-contained -o $publishDirectory | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    $licenseFiles = @(
        (Join-Path $PSScriptRoot 'LICENSE')
        (Join-Path $PSScriptRoot 'LICENSE.Flow.Launcher.Plugin.txt')
    )
    Copy-Item -LiteralPath $licenseFiles -Destination $publishDirectory

    $stagedPackage = Join-Path $stagingDirectory $packageName
    $packageItems = Get-ChildItem -LiteralPath $publishDirectory | Where-Object Name -NotIn $hostAssemblies
    Compress-Archive -LiteralPath $packageItems.FullName -DestinationPath $stagedPackage
    Move-Item -LiteralPath $stagedPackage -Destination $packagePath -Force
    Write-Output $packagePath
} finally {
    $resolvedStagingDirectory = (Resolve-Path -LiteralPath $stagingDirectory).ProviderPath
    if ([System.IO.Path]::GetDirectoryName($resolvedStagingDirectory) -eq $outputDirectory) {
        Remove-Item -LiteralPath $resolvedStagingDirectory -Recurse -Force
    }
}
