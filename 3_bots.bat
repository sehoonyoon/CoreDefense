@echo off
title CoreDefense Bots
cd /d "%~dp0"
set "HERE=%~dp0"
if not "%HERE:\Temp1_=%"=="%HERE%" (
  echo [!] You are running this inside the zip.
  echo     Right-click the zip, choose "Extract All", then run it from the extracted folder.
  pause
  exit /b 1
)
if not exist "BotClient\" (
  echo BotClient folder not found. Extract the whole zip first.
  pause
  exit /b 1
)
echo [CoreDefense] 2 bots join as teammates. Close this window to remove them.
dotnet run --project BotClient -- 2
pause
