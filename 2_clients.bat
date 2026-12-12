@echo off
title CoreDefense Clients
cd /d "%~dp0"
set "HERE=%~dp0"
if not "%HERE:\Temp1_=%"=="%HERE%" (
  echo [!] You are running this inside the zip.
  echo     Right-click the zip, choose "Extract All", then run it from the extracted folder.
  pause
  exit /b 1
)
if not exist "Build\Windows\CoreDefense.exe" (
  echo Build\Windows\CoreDefense.exe not found. Extract the whole zip first.
  pause
  exit /b 1
)
rem Two clients side by side (1280x720 windowed)
start "" "Build\Windows\CoreDefense.exe" -nick Player1 -role tank
start "" "Build\Windows\CoreDefense.exe" -nick Player2 -role healer
echo [CoreDefense] Started 2 clients (Player1 = tank, Player2 = healer).
echo If no game window appears, run Build\Windows\CoreDefense.exe directly.
pause
