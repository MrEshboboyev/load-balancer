@echo off
setlocal
cd /d "%~dp0"
call npm.cmd --prefix src/web ci --no-audit --no-fund || exit /b 1
call npm.cmd --prefix src/web run build || exit /b 1
dotnet build src/Relay -c Release || exit /b 1
dotnet src/Relay/bin/Release/net10.0/Relay.dll
