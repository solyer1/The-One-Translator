@echo off
echo ========================================================
echo Building The One Translator Installer (v5.0)
echo ========================================================
cd /d "%~dp0"

echo [1/3] Publishing self-contained .NET 10 binaries...
dotnet publish TheOneTranslator_Wpf\TheOneTranslator.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o "Publish_SelfContained"
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Dotnet publish failed!
    pause
    exit /b %ERRORLEVEL%
)

echo [2/3] Preparing default config...
if not exist "Publish_SelfContained\config.json" (
    copy "Dropping\config.json" "Publish_SelfContained\config.json" >nul
)

echo [3/3] Compiling Inno Setup package...
set "ISCC_PATH=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not exist "%ISCC_PATH%" (
    set "ISCC_PATH=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
)
if not exist "%ISCC_PATH%" (
    set "ISCC_PATH=%ProgramFiles%\Inno Setup 6\ISCC.exe"
)
if not exist "%ISCC_PATH%" (
    set "ISCC_PATH=%LOCALAPPDATA%\Programs\Antigravity IDE\resources\app\node_modules\innosetup\bin\ISCC.exe"
)

"%ISCC_PATH%" "installer.iss"
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Inno Setup compilation failed!
    pause
    exit /b %ERRORLEVEL%
)

echo [4/4] Updating docs download package (TheOneTranslator_v5.0_Setup.zip)...
copy /y "Installer_Output\TheOneTranslator_v5.0_Setup.exe" "docs\TheOneTranslator_v5.0_Setup.exe" >nul
powershell -NoProfile -Command "Compress-Archive -Path 'docs\TheOneTranslator_v5.0_Setup.exe' -DestinationPath 'docs\TheOneTranslator_v5.0_Setup.zip' -Force"

echo.
echo ========================================================
echo SUCCESS! Updated installer ready for release:
echo   1. Installer EXE: Installer_Output\TheOneTranslator_v5.0_Setup.exe
echo   2. Website ZIP:   docs\TheOneTranslator_v5.0_Setup.zip
echo ========================================================
echo To push this update to your live website:
echo   git add docs/ .
echo   git commit -m "update: release new build"
echo   git push origin main
echo ========================================================
pause
