#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
OUTPUT_DIR="${PROJECT_ROOT}/docker/jellyfin-config/plugins/Jellyfin.Plugin.Abr"

echo "[install-plugin] Building plugin..."
mkdir -p "${OUTPUT_DIR}"
docker build \
  -f "${PROJECT_ROOT}/docker/Dockerfile.plugin-build" \
  -o "${OUTPUT_DIR}" \
  "${PROJECT_ROOT}"

echo "[install-plugin] Build complete. Output: ${OUTPUT_DIR}"

if docker ps --format '{{.Names}}' | grep -q 'jellyfin-abr-dev'; then
  echo "[install-plugin] Restarting jellyfin-abr-dev..."
  docker restart jellyfin-abr-dev
  echo "[install-plugin] Restarted successfully."
else
  echo "[install-plugin] Warning: jellyfin-abr-dev is not running. Start it with: docker compose -f docker/docker-compose.yml up -d"
fi

echo "[install-plugin] Done."
