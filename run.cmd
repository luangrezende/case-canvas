@echo off
setlocal
cd /d "%~dp0"
set "STAGE=%~dp0.build\publish"
set "APP=%~dp0app"

dotnet publish src\PcScreens\PcScreens.csproj -c Release -o "%STAGE%" --nologo -v q
if errorlevel 1 (
  echo Build falhou; a versao aberta continua rodando.
  exit /b 1
)

if not "%~1"=="" (
  "%STAGE%\PcScreens.exe" %*
  exit /b %errorlevel%
)

taskkill /im PcScreens.exe /f >nul 2>&1
robocopy "%STAGE%" "%APP%" /mir /njh /njs /ndl /nfl /np >nul
if errorlevel 8 (
  echo Copia para %APP% falhou.
  exit /b 1
)
start "" "%APP%\PcScreens.exe"
echo Telas do PC aberto (%APP%\PcScreens.exe).
