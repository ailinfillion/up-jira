# Instala o actualiza el registro de horas de Claude Code en esta PC:
#   - publica mcp-server en %USERPROFILE%\.upjira\bin (deteniendo el proceso si estaba corriendo)
#   - publica la libreta de notas (widget/) en %USERPROFILE%\.upjira\widget y crea el acceso directo «Libreta» en el
#     escritorio; start-upjira.ps1 la abre junto con el servicio
#   - copia start-upjira.ps1 y upjira-call.py a %USERPROFILE%\.upjira y los comandos /horas-jira y /resumen-sprint
#     a ~/.claude/commands
#   - si no existe %USERPROFILE%\.upjira\config.json, lo crea desde config.example.json (completalo con tu proyecto
#     Jira y la marca del resumen; reglas del equipo en %USERPROFILE%\.upjira\reglas.md)
#   - con -Autostart crea el acceso directo en la carpeta Inicio de Windows
#   - lo deja corriendo en http://localhost:5100
# No registra el MCP en Claude Code (lleva el API token de Jira): ver docs/registro-horas.md.
param([switch]$Autostart)
$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot -Parent
$dir = "$env:USERPROFILE\.upjira"

$running = Get-Process UpJira.McpServer, UpJira.Widget -ErrorAction SilentlyContinue
if ($running) {
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 15
}

New-Item -ItemType Directory -Force "$dir\logs", "$env:USERPROFILE\.claude\commands" | Out-Null
dotnet publish "$repo\mcp-server" -c Release -o "$dir\bin" --nologo
if ($LASTEXITCODE -ne 0) { throw 'Falló dotnet publish' }
dotnet publish "$repo\widget" -c Release -o "$dir\widget" --nologo
if ($LASTEXITCODE -ne 0) { throw 'Falló dotnet publish del widget' }

$link = (New-Object -ComObject WScript.Shell).CreateShortcut("$([Environment]::GetFolderPath('Desktop'))\Libreta.lnk")
$link.TargetPath = "$dir\widget\UpJira.Widget.exe"
$link.WorkingDirectory = "$dir\widget"
$link.Description = 'Libreta de trabajo (UpJira)'
$link.Save()

Copy-Item "$PSScriptRoot\start-upjira.ps1", "$PSScriptRoot\upjira-call.py" $dir -Force
Copy-Item "$PSScriptRoot\horas-jira.md", "$PSScriptRoot\resumen-sprint.md" "$env:USERPROFILE\.claude\commands\" -Force
if (-not (Test-Path "$dir\config.json")) {
    Copy-Item "$PSScriptRoot\config.example.json" "$dir\config.json"
    Write-Host "Creado $dir\config.json desde el ejemplo: completá Tracking.JiraProjects y la sección Report."
}

if ($Autostart) {
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut("$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup\UpJira.lnk")
    $shortcut.TargetPath = 'powershell.exe'
    $shortcut.Arguments = "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$dir\start-upjira.ps1`""
    $shortcut.Save()
}

& "$dir\start-upjira.ps1"
Write-Host "UpJira corriendo en http://localhost:5100 (logs en $dir\logs). Libreta abierta; acceso directo «Libreta» en el escritorio."
