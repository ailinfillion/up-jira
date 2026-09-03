@echo off
cd /d "C:\Users\Ailin\Desktop\upjira"

docker info >nul 2>&1
if errorlevel 1 (
    echo Docker Desktop no esta corriendo, arrancandolo...
    start "" "C:\Program Files\Docker\Docker\Docker Desktop.exe"
)

:waitdocker
docker info >nul 2>&1
if errorlevel 1 (
    echo Esperando a Docker Desktop...
    timeout /t 3 /nobreak >nul
    goto waitdocker
)

echo Levantando UpJira...
docker compose -p upjira up -d
timeout /t 5 /nobreak >nul
start "" "http://localhost:8080"
