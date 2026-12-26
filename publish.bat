@echo off
setlocal
cd /d "%~dp0"
call toolchain.bat
call build.bat || exit /b 1
dotnet publish App\XPC.csproj -c Release -r win-x64 --self-contained true --no-restore -o portable -p:UseSharedCompilation=false || exit /b 1
