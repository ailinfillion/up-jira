# Levanta el servicio local de UpJira (registro de sesiones + MCP) en segundo plano, si no está corriendo, y la
# libreta de notas (widget de escritorio) si está instalada y no está abierta.
# Lo copia install.ps1 a %USERPROFILE%\.upjira; es lo que ejecuta el acceso directo de inicio de Windows.
$dir = "$env:USERPROFILE\.upjira"
if (-not (Get-NetTCPConnection -LocalPort 5100 -State Listen -ErrorAction SilentlyContinue)) {
    New-Item -ItemType Directory -Force "$dir\logs" | Out-Null
    Start-Process -FilePath "$dir\bin\UpJira.McpServer.exe" -ArgumentList '--urls','http://localhost:5100' -WorkingDirectory "$dir\bin" -WindowStyle Hidden -RedirectStandardOutput "$dir\logs\out.log" -RedirectStandardError "$dir\logs\err.log"
}
if ((Test-Path "$dir\widget\UpJira.Widget.exe") -and -not (Get-Process UpJira.Widget -ErrorAction SilentlyContinue)) {
    Start-Process -FilePath "$dir\widget\UpJira.Widget.exe" -WorkingDirectory "$dir\widget"
}
