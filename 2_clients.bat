@echo off
chcp 65001 > nul
cd /d "%~dp0"
echo "%~dp0" | find /i "\Temp1_" > nul && (
  echo [!] You are running this inside the zip. Right-click the zip, "Extract All", then run it from the extracted folder.
  pause
  exit /b 1
)
if not exist "Build\Windows\CoreDefense.exe" (
  echo Build\Windows\CoreDefense.exe not found.
  pause
  exit /b 1
)
rem Two clients side by side (1280x720 windowed)
start "" "Build\Windows\CoreDefense.exe" -nick Player1 -role tank
timeout /t 2 > nul
start "" "Build\Windows\CoreDefense.exe" -nick Player2 -role healer
