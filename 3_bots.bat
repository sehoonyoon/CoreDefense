@echo off
chcp 65001 > nul
title CoreDefense Bots
cd /d "%~dp0"
echo "%~dp0" | find /i "\Temp1_" > nul && (
  echo [!] You are running this inside the zip. Right-click the zip, "Extract All", then run it from the extracted folder.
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
