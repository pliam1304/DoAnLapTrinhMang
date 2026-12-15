param(
    [Parameter(Mandatory)][ipaddress]$ServerIp,
    [string]$CertDir = 'C:\PhongMayCerts',
    [switch]$InstallOnly
)
$ErrorActionPreference = 'Stop'
if ($ServerIp.AddressFamily -ne 'InterNetwork') { throw 'Use an IPv4 address.' }
$root = Join-Path $env:LOCALAPPDATA 'PhongMay'
$zip = Join-Path $root 'Agent-Windows.zip'
$base = 'https://github.com/pliam1304/DoAnLapTrinhMang/releases/latest/download'
New-Item -ItemType Directory -Force -Path $root | Out-Null
Invoke-WebRequest -UseBasicParsing "$base/SHA256SUMS.txt" -OutFile "$root/SHA256SUMS.txt"
$line = Get-Content "$root/SHA256SUMS.txt" | Where-Object { $_ -match '^[a-f0-9]{64}  Agent-Windows\.zip$' }
if (!$line) { throw 'Missing Agent checksum.' }
Invoke-WebRequest -UseBasicParsing "$base/Agent-Windows.zip" -OutFile $zip
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
if ($hash -ne ($line -split ' ')[0]) { throw 'Invalid Agent checksum.' }
$dest = Join-Path $root 'Agent'
Expand-Archive -LiteralPath $zip -DestinationPath $dest -Force
function Test-AgentRuntime {
    (Get-Command dotnet -ErrorAction SilentlyContinue) -and
        ((dotnet --list-runtimes) -match '^Microsoft.NETCore.App 8\.')
}
if (!(Test-AgentRuntime)) {
    if (!(Get-Command winget -ErrorAction SilentlyContinue)) { throw 'Install .NET Runtime 8 from https://dotnet.microsoft.com/download/dotnet/8 and retry.' }
    winget install --exact --id Microsoft.DotNet.Runtime.8 --source winget
    $env:Path += ";$env:ProgramFiles\dotnet"
    if (!(Test-AgentRuntime)) { throw 'Check .NET Runtime 8 installation and retry.' }
}
Write-Host "Installed Agent in $dest"
if (!$InstallOnly) {
    Write-Host 'Starting classroom Agent with screen sharing and remote control. Press Ctrl+C to stop.'
    & "$dest\lan-agent-windows.ps1" -ServerIp $ServerIp.IPAddressToString -CertDir $CertDir
}
