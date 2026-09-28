@echo off
title The One Translator V4
cd /d "%~dp0"
start /b "" dotnet run --project TheOneTranslator_Wpf\TheOneTranslator.csproj -c Release
exit
