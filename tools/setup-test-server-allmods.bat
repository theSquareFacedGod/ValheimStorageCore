@echo off
rem Like setup-test-server.bat, but copies ALL mods and settings of your r2modman profile to the test server
rem (use it when another mod refuses to join a server without it). Your old Storage Core copy is skipped.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup-test-server.ps1" -AllMods %*
pause
