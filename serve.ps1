# Serve the CoinChain WebGL build on the LAN with Python's static file server.
# Usage:  powershell -ExecutionPolicy Bypass -File serve.ps1 [-Port 8080] [-Bind 0.0.0.0]
# The build has compression disabled, so no special headers are needed. Ctrl+C stops the server.
param(
    [int]$Port = 8080,
    [string]$Bind = "0.0.0.0",
    [string]$Root = (Join-Path $PSScriptRoot "Unity\Build\WebGL")
)

if (-not (Test-Path (Join-Path $Root "index.html"))) {
    Write-Error "No build at $Root - build first (see README.md, 'Unity prototype')."
    exit 1
}

$py = Get-Command python -ErrorAction SilentlyContinue
if (-not $py) { $py = Get-Command python3 -ErrorAction SilentlyContinue }
if (-not $py) { $py = Get-Command py -ErrorAction SilentlyContinue }
if (-not $py) {
    Write-Error "Python not found. Any static server works, e.g.: npx http-server `"$Root`" -p $Port -a 0.0.0.0"
    exit 1
}

$ips = @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue |
    Where-Object { $_.IPAddress -notlike "127.*" -and $_.IPAddress -notlike "169.254.*" } |
    Sort-Object -Property @{ Expression = { if ($_.InterfaceAlias -match "Wi-?Fi|Wireless|WLAN") { 0 } elseif ($_.InterfaceAlias -match "Ethernet") { 1 } else { 2 } } } |
    Select-Object -ExpandProperty IPAddress)

Write-Host ""
Write-Host "CoinChain WebGL - serving $Root"
Write-Host "  this PC:  http://localhost:$Port/"
foreach ($ip in $ips) { Write-Host "  phone:    http://${ip}:$Port/        (same Wi-Fi; allow Python through the Windows firewall if asked)" }
Write-Host "  options:  ?autostart=endless  ?autostart=run40  ?seed=123  ?demo=1  ?mute=1"
Write-Host ""

& $py.Source -m http.server $Port --bind $Bind --directory $Root
