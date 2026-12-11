@echo off
chcp 65001 > nul
title CoreDefense Server
cd /d "%~dp0"
echo "%~dp0" | find /i "\Temp1_" > nul && (
  echo [!] You are running this inside the zip. Right-click the zip, "Extract All", then run it from the extracted folder.
  pause
  exit /b 1
)
if not exist "GameServer\" (
  echo GameServer folder not found. Extract the whole zip first.
  pause
  exit /b 1
)
echo [CoreDefense] Starting server... (.NET 8 SDK or later required)
dotnet run --project GameServer
pause
