@echo off
echo Building GtaVCheatLauncher (.NET Framework 4.8, tiny exe)...
dotnet build -c Release
if %ERRORLEVEL% NEQ 0 (
    echo Build failed! Make sure the .NET 8 SDK is installed.
    pause
    exit /b %ERRORLEVEL%
)
echo.
echo Build succeeded! Executable location:
echo   bin\Release\net48\GtaVCheatLauncher.exe
pause
