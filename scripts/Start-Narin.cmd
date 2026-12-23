@echo off
cd /d "%~dp0"
echo Narin POS opens at http://127.0.0.1:5278
echo Keep this window open. Press Ctrl+C here to stop the register.
Market.Web.exe --open
if errorlevel 1 pause
