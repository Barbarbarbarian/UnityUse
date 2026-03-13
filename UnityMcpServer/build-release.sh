#!/bin/bash
# Build release binaries for all platforms

set -e

VERSION=${1:-"1.0.0"}
OUTPUT_DIR="./releases/v${VERSION}"

echo "Building UnityMcpServer v${VERSION}..."

# Clean output directory
rm -rf "${OUTPUT_DIR}"
mkdir -p "${OUTPUT_DIR}"

# Windows x64
echo "Building for Windows x64..."
dotnet publish -c Release -r win-x64 --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:DebugType=None \
    -p:Version="${VERSION}" \
    -o "${OUTPUT_DIR}/win-x64"

# macOS x64
echo "Building for macOS x64..."
dotnet publish -c Release -r osx-x64 --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:DebugType=None \
    -p:Version="${VERSION}" \
    -o "${OUTPUT_DIR}/osx-x64"

# macOS ARM64
echo "Building for macOS ARM64..."
dotnet publish -c Release -r osx-arm64 --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:DebugType=None \
    -p:Version="${VERSION}" \
    -o "${OUTPUT_DIR}/osx-arm64"

# Linux x64
echo "Building for Linux x64..."
dotnet publish -c Release -r linux-x64 --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:DebugType=None \
    -p:Version="${VERSION}" \
    -o "${OUTPUT_DIR}/linux-x64"

echo ""
echo "Build complete! Output in ${OUTPUT_DIR}"
echo ""
ls -lh "${OUTPUT_DIR}"/*/
