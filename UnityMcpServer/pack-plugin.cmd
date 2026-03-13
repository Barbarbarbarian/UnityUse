@echo off
setlocal enabledelayedexpansion

REM Pack MCP Server + Skill as Claude Code Plugin
REM Usage: pack-plugin.cmd [version]

set VERSION=%1
if "%VERSION%"=="" set VERSION=1.0.0

set SCRIPT_DIR=%~dp0
set PROJECT_ROOT=%SCRIPT_DIR%..
set OUTPUT_DIR=%SCRIPT_DIR%plugin-packs\v%VERSION%
set PLUGIN_NAME=nova-unity-mcp

echo ============================================================
echo Packing %PLUGIN_NAME% v%VERSION%
echo ============================================================

REM Clean output directory
if exist "%OUTPUT_DIR%\%PLUGIN_NAME%" rmdir /s /q "%OUTPUT_DIR%\%PLUGIN_NAME%"
mkdir "%OUTPUT_DIR%\%PLUGIN_NAME%"

set PLUGIN_DIR=%OUTPUT_DIR%\%PLUGIN_NAME%

REM 1. Copy Skill files
echo Copying Skill...
mkdir "%PLUGIN_DIR%\skills\nova-unity"
xcopy /E /I /Y "%PROJECT_ROOT%\NovaUnityMcpSkill\*" "%PLUGIN_DIR%\skills\nova-unity\"

REM 2. Copy documentation
echo Copying documentation...
copy "%PROJECT_ROOT%\NovaUnityMcpPlugin\PLUGIN_DEPLOYMENT_GUIDE.md" "%PLUGIN_DIR%\" >nul

REM 3. Create plugin.json
echo Creating plugin manifest...
mkdir "%PLUGIN_DIR%\.claude-plugin"
(
echo {
echo   "name": "nova-unity-mcp",
echo   "version": "%VERSION%",
echo   "description": "Use Nova Unity MCP to operate Unity Editor. Create objects, modify components, and control scenes via scripts.",
echo   "author": {
echo     "name": "cyberMaestro",
echo     "url": "https://github.com/cybermaestro"
echo   },
echo   "repository": "https://github.com/cybermaestro/nova-unity-mcp",
echo   "license": "MIT",
echo   "keywords": ["unity", "game-development", "editor", "mcp"],
echo   "skills": "./skills/"
echo }
) > "%PLUGIN_DIR%\.claude-plugin\plugin.json"

REM 4. Build and copy MCP Server
echo Building MCP Server...
call "%SCRIPT_DIR%build-release.cmd" %VERSION%

echo Copying server binaries...
mkdir "%PLUGIN_DIR%\servers"
xcopy /E /I /Y "%SCRIPT_DIR%releases\v%VERSION%\*" "%PLUGIN_DIR%\servers\"

REM 5. Create MCP configuration templates
echo Creating MCP configuration templates...

REM Windows template
(
echo {
echo   "mcpServers": {
echo     "nova-unity": {
echo       "command": "${CLAUDE_PLUGIN_ROOT}/servers/win-x64/UnityMcpServer.exe"
echo     }
echo   }
echo }
) > "%PLUGIN_DIR%\.mcp.json.windows"

REM Unix template
(
echo {
echo   "mcpServers": {
echo     "nova-unity": {
echo       "command": "${CLAUDE_PLUGIN_ROOT}/servers/osx-arm64/UnityMcpServer"
echo     }
echo   }
echo }
) > "%PLUGIN_DIR%\.mcp.json.unix"

REM 6. Create README
(
echo # Nova Unity MCP Plugin
echo.
echo Claude Code Plugin for operating Unity Editor via MCP.
echo.
echo ## Installation
echo.
echo ### 1. Copy to Claude Code plugins directory
echo.
echo ```cmd
echo REM Windows
echo xcopy /E /I "%PLUGIN_NAME%" "%%USERPROFILE%%\.claude\plugins\%PLUGIN_NAME%"
echo ```
echo.
echo ### 2. Configure MCP Server
echo.
echo Copy the appropriate `.mcp.json` template to your settings:
echo.
echo - **Windows**: Rename `.mcp.json.windows` to `.mcp.json`
echo - **macOS ARM**: Rename `.mcp.json.unix` and update path to `osx-arm64`
echo - **macOS Intel**: Rename `.mcp.json.unix` and update path to `osx-x64`
echo - **Linux**: Update path to `linux-x64`
echo.
echo ### 3. Install Unity Package
echo.
echo Copy `NovaUnityMcpPackage` to your Unity project's Packages folder.
echo.
echo ## Usage
echo.
echo ```
echo /nova-unity
echo ```
echo.
echo ## Version: %VERSION%
) > "%PLUGIN_DIR%\README.md"

echo.
echo ============================================================
echo Pack complete!
echo ============================================================
echo.
echo Output: %OUTPUT_DIR%
echo.

dir "%OUTPUT_DIR%\%PLUGIN_NAME%"
echo.

REM Show total size
for /f %%A in ('dir /s "%PLUGIN_DIR%" ^| findstr /C:"File(s)"') do set TOTAL=%%A
echo Total files copied.

echo.
echo Next steps:
echo 1. Copy %PLUGIN_DIR% to ~/.claude/plugins/%PLUGIN_NAME%
echo 2. Configure .mcp.json based on your platform
echo 3. Install Unity Package to your project
