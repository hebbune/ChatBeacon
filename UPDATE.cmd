@echo off
setlocal
cd /d "%~dp0"
git pull --ff-only
if errorlevel 1 (
  echo Update failed. Local files were not reset. Resolve the Git error before building.
  pause
  exit /b 1
)
call BUILD.cmd
exit /b %ERRORLEVEL%
