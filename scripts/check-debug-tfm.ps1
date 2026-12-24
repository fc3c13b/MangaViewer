param(
    [string]$ProjectPath = "MangaViewer.csproj",
    [string]$LaunchPath = ".vscode/launch.json"
)

$ErrorActionPreference = "Stop"

if (!(Test-Path $ProjectPath)) {
    throw "Project file not found: $ProjectPath"
}
if (!(Test-Path $LaunchPath)) {
    throw "Launch file not found: $LaunchPath"
}

[xml]$projectXml = Get-Content -Path $ProjectPath -Raw
$tfmNode = $projectXml.Project.PropertyGroup.TargetFramework | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($tfmNode)) {
    throw "TargetFramework not found in $ProjectPath"
}
$targetFramework = $tfmNode.Trim()

$launchJson = Get-Content -Path $LaunchPath -Raw | ConvertFrom-Json
$dotnetConfig = $launchJson.configurations |
    Where-Object { $_.type -eq "coreclr" -and $_.request -eq "launch" -and $_.program } |
    Select-Object -First 1

if ($null -eq $dotnetConfig) {
    throw "No coreclr launch configuration with program found in $LaunchPath"
}

$programPath = [string]$dotnetConfig.program
if ($programPath -notmatch [regex]::Escape($targetFramework)) {
    throw "TFM mismatch: csproj TargetFramework=$targetFramework but launch program=$programPath"
}

Write-Host "TFM check passed: $targetFramework == $programPath"
