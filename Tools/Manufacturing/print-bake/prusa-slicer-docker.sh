#!/usr/bin/env bash
# Headless PrusaSlicer through the community CLI-only Docker image.
# Optional fallback when no native prusa-slicer-console/prusa-slicer CLI is
# available or the native binary fails headlessly. Requires a running Docker daemon.
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
WORK_ROOT="${TMPDIR:-/tmp}"

exec docker run --rm \
  --user "$(id -u):$(id -g)" \
  -v "${REPO_ROOT}:${REPO_ROOT}" \
  -v "${WORK_ROOT}:${WORK_ROOT}" \
  ghcr.io/raykholo/prusaslicer:latest \
  prusa-slicer "$@"
