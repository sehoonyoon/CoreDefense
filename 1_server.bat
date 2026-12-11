@echo off
chcp 65001 > nul
title CoreDefense Server
cd /d "%~dp0"
echo [CoreDefense] Starting server... (.NET 8 SDK or later required)
dotnet run --project GameServer
pause
