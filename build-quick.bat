@echo off
rem Quick rebuild without copying game DLLs again (window closes automatically).
set NOPAUSE=1
call "%~dp0build.bat" -SkipCopy
