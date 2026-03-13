@echo off
setlocal enabledelayedexpansion

REM Build release binaries for Windows
REM Usage: build-release.cmd [version]

set VERSION=%1
if "%VERSION%"=="" set VERSION=1.0.0

set SCRIPT_DIR=%~dp0
set OUTPUT_DIR=%SCRIPT_DIR%releases\v%VERSION%

echo ============================================================
echo Building UnityMcpServer v%VERSION%
echo ============================================================

REM Clean output directory
if exist "%OUTPUT_DIR%" (
    echo Cleaning output directory...
    rmdir /s /q "%OUTPUT_DIR%"
)
mkdir "%OUTPUT_DIR%"

REM Windows x64
echo.
echo Building for Windows x64...
dotnet publish "%SCRIPT_DIR%UnityMcpServer.csproj" ^
    -c Release ^
    -r win-x64 ^
    --self-contained true ^
    -p:PublishSingleFile=true ^
    -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:EnableCompressionInSingleFile=true ^
    -p:DebugType=None ^
    -p:Version=%VERSION% ^
    -o "%OUTPUT_DIR%\win-x64"

if %ERRORLEVEL% neq 0 (
    echo Build FAILED!
    exit /b 1
)

echo.
echo ============================================================
echo Build complete!
echo ============================================================
echo.
echo Output directory: %OUTPUT_DIR%
echo.

REM Show file sizes
dir "%OUTPUT_DIR%\win-x64\*.exe"
echo.

REM Show total size
for /f %%A in ('dir /s "%OUTPUT_DIR%" ^| findstr /C:"File(s)"') do set SIZE=%%A
echo Total size: %SIZE% bytes

echo.
echo Usage in Claude Code settings.json:
echo {
echo   "mcpServers": {
echo     "nova-unity": {
echo       "command": "%OUTPUT_DIR:\=\\%\\win-x64\\UnityMcpServer.exe"
echo     }
echo   }
echo }
