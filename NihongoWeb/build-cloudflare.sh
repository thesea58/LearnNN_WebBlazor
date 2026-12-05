#!/usr/bin/env bash
set -euo pipefail

# Build script for Cloudflare Workers Builds / GitHub Actions (Linux)
# Installs .NET 10 SDK on demand and publishes NihongoWeb (Blazor WebAssembly) to ./publish/wwwroot

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export DOTNET_NOLOGO=1

if command -v dotnet >/dev/null 2>&1 && dotnet --version | grep -q '^10\.'; then
  echo "==> Using preinstalled .NET $(dotnet --version)"
else
  DOTNET_DIR="$HOME/.dotnet"
  if [ ! -x "$DOTNET_DIR/dotnet" ]; then
    echo "==> Installing .NET 10 SDK into $DOTNET_DIR..."
    curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
    chmod +x /tmp/dotnet-install.sh
    /tmp/dotnet-install.sh --channel 10.0 --install-dir "$DOTNET_DIR"
  fi
  export DOTNET_ROOT="$DOTNET_DIR"
  export PATH="$DOTNET_DIR:$PATH"
fi

echo "==> .NET SDK version: $(dotnet --version)"
GIT_SHA="${GITHUB_SHA:-$(git rev-parse --short=7 HEAD 2>/dev/null || echo 'local')}"
SHORT_SHA="${GIT_SHA:0:7}"
BUILD_TIME="$(date -u '+%Y-%m-%d %H:%M UTC')"
echo "==> Publishing NihongoWeb (Release) [rev: $SHORT_SHA | $BUILD_TIME]..."
rm -rf publish
dotnet publish NihongoWeb.csproj -c Release -o publish \
  -p:CompressionEnabled=false \
  -p:SourceRevisionId="$SHORT_SHA" \
  -p:BuildTimeUtc="$BUILD_TIME" \
  --nologo

# Remove _redirects because Workers Static Assets uses not_found_handling: single-page-application
rm -f publish/wwwroot/_redirects

# Keep 404.html fallback copy for compatibility
cp publish/wwwroot/index.html publish/wwwroot/404.html

echo "==> Build completed successfully: publish/wwwroot"
