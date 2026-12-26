@echo off
setlocal
cd /d "%~dp0"
call toolchain.bat
dotnet build XPC.slnx -c Release -m:1 -p:UseSharedCompilation=false || exit /b 1
dotnet run --project Tests -c Release --no-build || exit /b 1
