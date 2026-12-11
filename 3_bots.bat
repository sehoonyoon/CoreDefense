@echo off
chcp 65001 > nul
title CoreDefense Bots
cd /d "%~dp0"
echo [CoreDefense] 2 bots join as teammates. Close this window to remove them.
dotnet run --project BotClient -- 2
pause
