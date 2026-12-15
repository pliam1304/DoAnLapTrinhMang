param(
    [string]$ServerIp = "",
    [string]$ProjectDir = "C:\Projects\DoAnLapTrinhMang",
    [string]$CertDir = "C:\PhongMayCerts",
    [switch]$ClassroomFolder
)

$ErrorActionPreference = "Stop"
if ([string]::IsNullOrWhiteSpace($ServerIp)) {
    throw "Cần truyền -ServerIp bằng IPv4 hiện tại của Mac, ví dụ -ServerIp 172.16.1.67."
}
if ($ServerIp -notmatch '^([0-9]{1,3}\.){3}[0-9]{1,3}$') {
    throw "Không xác định được IPv4 của Server. Gọi lại với -ServerIp 172.16.1.67."
}

foreach ($name in 'ca.pem', 'agent.pem', 'agent.key') {
    if (-not (Test-Path (Join-Path $CertDir $name))) {
        throw "Thiếu certificate Agent: $(Join-Path $CertDir $name)"
    }
}

$keyFile = Join-Path $CertDir 'cluster.txt'
if (Test-Path -LiteralPath $keyFile -PathType Leaf) {
    $env:PHONGMAY_CLUSTER_KEY = (Get-Content -LiteralPath $keyFile -Raw).Trim()
}

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
Write-Host "Administrator = $($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator))"
if ($ClassroomFolder) {
    $env:PHONGMAY_CLASSROOM_Z_FOLDER = 'host-' + $env:COMPUTERNAME.ToLowerInvariant()
    $folder = 'Z:\' + $env:PHONGMAY_CLASSROOM_Z_FOLDER
    if ([IO.DriveInfo]::new('Z:\').DriveType -ne [IO.DriveType]::Network) {
        Write-Warning 'Khong thay o mang Z: trong phien nay. Kiem tra lai mapping truoc khi theo doi.'
    } elseif (-not (Test-Path -LiteralPath $folder -PathType Container)) {
        Write-Warning "Khong truy cap duoc thu muc $folder"
    } else {
        Write-Host "Classroom folder = $folder"
    }
}

$env:PHONGMAY_SECURITY_PROFILE = 'lan'
$env:PHONGMAY_BIND_HOST = '127.0.0.1'
$env:PHONGMAY_EXPECTED_SERVER_IDENTITY_TYPE = 'ip'
$env:PHONGMAY_EXPECTED_SERVER_IDENTITY = $ServerIp
$env:PHONGMAY_CA_CERTIFICATE_PATH = (Join-Path $CertDir 'ca.pem')
$env:PHONGMAY_AGENT_CERTIFICATE_PATH = (Join-Path $CertDir 'agent.pem')
$env:PHONGMAY_AGENT_PRIVATE_KEY_PATH = (Join-Path $CertDir 'agent.key')
$env:PHONGMAY_AGENT_IDENTITY_TYPE = 'uri'
$env:PHONGMAY_MASK_HOST_IDENTITY = 'false'
$env:PHONGMAY_ALLOW_OS_CAPTURE = 'true'
$env:PHONGMAY_ALLOW_REAL_SHUTDOWN = 'false'

$tcpPort = if ($env:PHONGMAY_TCP_PORT) { $env:PHONGMAY_TCP_PORT } else { '8888' }
Write-Host "Agent -> Server ${ServerIp}:$tcpPort"
$dll = Join-Path $PSScriptRoot 'QuanLyPhongMay.Agent.dll'
if (Test-Path -LiteralPath $dll -PathType Leaf) {
    dotnet $dll --server $ServerIp
    return
}
Set-Location $ProjectDir
dotnet run --project .\src\QuanLyPhongMay.Agent\QuanLyPhongMay.Agent.csproj --no-launch-profile -- --server $ServerIp
