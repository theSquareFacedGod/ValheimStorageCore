@echo off
rem Sets up the local Valheim dedicated server for Storage Core tests (see tools\setup-test-server.ps1).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup-test-server.ps1" %*
pause
