@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
echo.
echo Exit code: %ERRORLEVEL%
if "%NOPAUSE%"=="" pause
