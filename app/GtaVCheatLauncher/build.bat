@echo off
echo Publishing self-contained single-file GtaVCheatLauncher.exe...
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
if %ERRORLEVEL% NEQ 0 (
    echo Build failed! Make sure .NET 8 SDK is installed.
    pause
    exit /b %ERRORLEVEL%
)
echo.
echo Build succeeded! Executable location:
echo   bin\Release\net8.0-windows\win-x64\publish\GtaVCheatLauncher.exe
pause
