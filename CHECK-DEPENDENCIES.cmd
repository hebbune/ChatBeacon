@echo off
setlocal
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0CHECK-DEPENDENCIES.ps1" > "%~dp0dependency-check.log" 2>&1
set "RESULT=%ERRORLEVEL%"
type "%~dp0dependency-check.log"
echo.
echo Dependency check exit code: %RESULT%
echo Log: %~dp0dependency-check.log
pause
exit /b %RESULT%
