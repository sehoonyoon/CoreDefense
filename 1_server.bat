@echo off
title CoreDefense Server
cd /d "%~dp0"
set "HERE=%~dp0"
if not "%HERE:\Temp1_=%"=="%HERE%" (
  echo [!] You are running this inside the zip.
  echo     Right-click the zip, choose "Extract All", then run it from the extracted folder.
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
