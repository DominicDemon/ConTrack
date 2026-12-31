# Launch a loopback-only development API on the computer next to the scanner.
[CmdletBinding()]
param(
    [System.Net.IPAddress]$ScannerIp,
    [switch]$SkipWindowsBridge
)

$ErrorActionPreference = 'Stop'
$source = Split-Path -Parent $PSScriptRoot
$api = Join-Path $source 'Backend/ContractManagement.API/ContractManagement.API.csproj'
$bridge = Join-Path $source 'SystemAdmin/tools/ScanBridge/ScanBridge.csproj'
$useBridge = ($env:OS -eq 'Windows_NT') -and !$SkipWindowsBridge
if ($useBridge) {
    dotnet build $bridge -c Release
    if ($LASTEXITCODE -ne 0) { throw 'ScanBridge build failed. Use -SkipWindowsBridge for eSCL only.' }
}

$settings = @{
    ASPNETCORE_ENVIRONMENT = 'Development'
    ApplicationMode = 'Internal'
    Development__LaunchFrontends = 'false'
    NetworkScanners__Enabled = 'true'
    NetworkScanners__Discover = 'true'
    NetworkScanners__UseWindowsBridge = $useBridge.ToString()
}
if ($ScannerIp) { $settings['NetworkScanners__Addresses__0'] = $ScannerIp.ToString() }
$previous = @{}
try {
    foreach ($key in $settings.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $settings[$key])
    }
    dotnet run --project $api --no-launch-profile --urls http://127.0.0.1:5005
    if ($LASTEXITCODE -ne 0) { throw 'ConTrack API failed to start.' }
} finally {
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key]) }
}
