@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>&1
if errorlevel 1 (
  echo Install .NET 10 SDK x64 first: https://dotnet.microsoft.com/download/dotnet/10.0
  pause
  exit /b 1
)
dotnet --list-sdks | findstr /b /c:"10." >nul
if errorlevel 1 (
  echo .NET 10 SDK is required.
  pause
  exit /b 1
)
if not defined DALAMUD_HOME (
  if not exist "%APPDATA%\XIVLauncher\addon\Hooks\dev\Dalamud.dll" (
    echo Start XIVLauncher and Dalamud or set DALAMUD_HOME to the assembly directory.
    pause
    exit /b 1
  )
)
dotnet build "%~dp0ChatTwo\ChatBeacon.csproj" -c Release -o "%~dp0Plugin" > "%~dp0build.log" 2>&1
set "RESULT=%ERRORLEVEL%"
type "%~dp0build.log"
if not "%RESULT%"=="0" (
  echo Build failed. Send build.log for troubleshooting.
  pause
  exit /b %RESULT%
)
if not exist "%~dp0Plugin\ChatBeacon.dll" (
  echo Expected ChatBeacon.dll not generated.
  pause
  exit /b 1
)
if not exist "%~dp0Plugin\ChatBeacon.json" (
  echo Expected ChatBeacon.json not generated.
  pause
  exit /b 1
)
if not exist "%~dp0Plugin\Sounds" mkdir "%~dp0Plugin\Sounds"
copy /Y "%~dp0ChatTwo\Sounds\*.wav" "%~dp0Plugin\Sounds\" >nul
if errorlevel 1 (
  echo Sound files could not be copied.
  pause
  exit /b 1
)
echo.
echo Disable original Chat 2 AND the previous ChatBeacon companion before enabling this fork.
echo Add this DLL to Dalamud dev plugin locations:
echo %~dp0Plugin\ChatBeacon.dll
pause
