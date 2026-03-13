#!/bin/bash
# Pack MCP Server + Skill as Claude Code Plugin (per-platform)
# Usage: ./pack-plugin.sh [version]

set -e

VERSION=${1:-"0.0.1"}
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
PROJECT_ROOT="$(dirname "$SCRIPT_DIR")"
OUTPUT_DIR="${SCRIPT_DIR}/plugin-packs/v${VERSION}"
PLUGIN_NAME="nova-unity-mcp"

echo "============================================================"
echo "Packing ${PLUGIN_NAME} v${VERSION} (per-platform)"
echo "============================================================"

# Clean output directory
rm -rf "${OUTPUT_DIR}"
mkdir -p "${OUTPUT_DIR}"

# Function to create plugin for a specific platform
create_plugin() {
    local PLATFORM=$1
    local SERVER_DIR=$2
    local SERVER_EXE=$3
    local PLATFORM_DISPLAY=$4

    echo ""
    echo "Creating plugin for ${PLATFORM_DISPLAY}..."

    local PLUGIN_DIR="${OUTPUT_DIR}/${PLUGIN_NAME}-${PLATFORM}"
    rm -rf "${PLUGIN_DIR}"
    mkdir -p "${PLUGIN_DIR}"

    # 1. Copy Skill files
    mkdir -p "${PLUGIN_DIR}/skills/nova-unity"
    cp -r "${PROJECT_ROOT}/NovaUnityMcpSkill/"* "${PLUGIN_DIR}/skills/nova-unity/"

    # 2. Create .claude-plugin/plugin.json
    mkdir -p "${PLUGIN_DIR}/.claude-plugin"
    cat > "${PLUGIN_DIR}/.claude-plugin/plugin.json" << EOF
{
  "name": "nova-unity-mcp",
  "version": "${VERSION}",
  "description": "Use Nova Unity MCP to operate Unity Editor. Create objects, modify components, and control scenes via scripts.",
  "author": {
    "name": "cyberMaestro",
    "url": "https://github.com/cybermaestro"
  },
  "repository": "https://github.com/cybermaestro/nova-unity-mcp",
  "license": "MIT",
  "keywords": ["unity", "game-development", "editor", "mcp"],
  "skills": "./skills/"
}
EOF

    # 3. Create .mcp.json (platform-specific, ready to use)
    cat > "${PLUGIN_DIR}/.mcp.json" << EOF
{
  "mcpServers": {
    "nova-unity": {
      "command": "\${CLAUDE_PLUGIN_ROOT}/server/${SERVER_EXE}"
    }
  }
}
EOF

    # 4. Copy server binary
    mkdir -p "${PLUGIN_DIR}/server"
    cp "${SCRIPT_DIR}/releases/v${VERSION}/${SERVER_DIR}/${SERVER_EXE}" "${PLUGIN_DIR}/server/"

    # 5. Create README
    cat > "${PLUGIN_DIR}/README.md" << EOF
# Nova Unity MCP Plugin (${PLATFORM_DISPLAY})

Claude Code Plugin for operating Unity Editor via MCP.

## Version
${VERSION}

## Platform
${PLATFORM_DISPLAY}

## Installation

### 1. Copy to Claude Code plugins directory

\`\`\`bash
# macOS / Linux
cp -r . ~/.claude/plugins/nova-unity-mcp

# Windows (PowerShell)
Copy-Item -Recurse . "$env:USERPROFILE\\.claude\\plugins\\nova-unity-mcp"
\`\`\`

### 2. Configure MCP Server

The \`.mcp.json\` file is already configured. Just copy it to your settings:

\`\`\`bash
# Merge with existing settings or copy directly
cp .mcp.json ~/.claude/settings.json
\`\`\`

Or manually add to \`~/.claude/settings.json\`:

\`\`\`json
{
  "mcpServers": {
    "nova-unity": {
      "command": "/path/to/nova-unity-mcp/server/${SERVER_EXE}"
    }
  }
}
\`\`\`

### 3. Install Unity Package

Copy \`NovaUnityMcpPackage\` to your Unity project's Packages folder.

## Usage

\`\`\`
/nova-unity
\`\`\`

## Requirements

- Unity 2021.3+
- Claude Code CLI
EOF

    # 6. Create ZIP archive
    cd "${OUTPUT_DIR}"
    local SIZE=$(du -sh "${PLUGIN_NAME}-${PLATFORM}" | cut -f1)
    if command -v zip &> /dev/null; then
        zip -r -q "${PLUGIN_NAME}-${PLATFORM}-v${VERSION}.zip" "${PLUGIN_NAME}-${PLATFORM}"
        local ZIP_SIZE=$(ls -lh "${PLUGIN_NAME}-${PLATFORM}-v${VERSION}.zip" | awk '{print $5}')
        echo "  Created: ${PLUGIN_NAME}-${PLATFORM}-v${VERSION}.zip (${ZIP_SIZE}, uncompressed: ${SIZE})"
    elif command -v powershell &> /dev/null; then
        powershell -Command "Compress-Archive -Path '${PLUGIN_NAME}-${PLATFORM}' -DestinationPath '${PLUGIN_NAME}-${PLATFORM}-v${VERSION}.zip' -Force" 2>/dev/null
        local ZIP_SIZE=$(ls -lh "${PLUGIN_NAME}-${PLATFORM}-v${VERSION}.zip" 2>/dev/null | awk '{print $5}')
        if [ -n "$ZIP_SIZE" ]; then
            echo "  Created: ${PLUGIN_NAME}-${PLATFORM}-v${VERSION}.zip (${ZIP_SIZE}, uncompressed: ${SIZE})"
        fi
    fi
}

# Build all platforms first
echo "Building MCP Server..."
cd "${SCRIPT_DIR}"
./build-release.sh "${VERSION}" > /dev/null 2>&1

# Create plugins for each platform
create_plugin "win-x64" "win-x64" "UnityMcpServer.exe" "Windows x64"
create_plugin "osx-x64" "osx-x64" "UnityMcpServer" "macOS Intel"
create_plugin "osx-arm64" "osx-arm64" "UnityMcpServer" "macOS Apple Silicon"
create_plugin "linux-x64" "linux-x64" "UnityMcpServer" "Linux x64"

# Show result
echo ""
echo "============================================================"
echo "Pack complete!"
echo "============================================================"
echo ""
echo "Output: ${OUTPUT_DIR}"
echo ""
ls -lh "${OUTPUT_DIR}/"*.zip 2>/dev/null || ls -la "${OUTPUT_DIR}/"
