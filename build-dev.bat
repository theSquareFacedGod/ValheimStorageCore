@echo off
rem Development build: also decompiles the game code into .\decompiled so the mod can be checked against it.
set NOPAUSE=1
call "%~dp0build.bat" -Decompile
