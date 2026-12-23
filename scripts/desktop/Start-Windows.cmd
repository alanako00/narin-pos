@echo off
setlocal
set "cpu=%PROCESSOR_ARCHITECTURE%"
if defined PROCESSOR_ARCHITEW6432 set "cpu=%PROCESSOR_ARCHITEW6432%"
set "arch="
if /I "%cpu%"=="ARM64" set "arch=arm64"
if /I "%cpu%"=="AMD64" set "arch=x64"
if not defined arch (
  echo This package requires 64-bit Windows on x64 or ARM64.
  pause
  exit /b 1
)
pushd "%~dp0app\win-%arch%" || exit /b 1
start "" "NarinPOS.exe"
popd
