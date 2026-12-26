@echo off
set DOTNET_CLI_TELEMETRY_OPTOUT=1
if not exist "%~dp0..\.sdk\dotnet.exe" exit /b 0
set "DOTNET_ROOT=%~dp0..\.sdk"
set "PATH=%DOTNET_ROOT%;%PATH%"
set "DOTNET_CLI_HOME=%DOTNET_ROOT%"
set "NUGET_PACKAGES=%DOTNET_ROOT%\packages"
