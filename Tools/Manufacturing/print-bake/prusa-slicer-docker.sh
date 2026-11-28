#!/usr/bin/env bash
# Headless PrusaSlicer through the community CLI-only Docker image.
# Use this as the editor tool's PrusaSlicer path when the system package only
# ships the GUI binary and no display/console binary is available.
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
WORK_ROOT="${TMPDIR:-/tmp}"

exec docker run --rm \
  --user "$(id -u):$(id -g)" \
  -v "${REPO_ROOT}:${REPO_ROOT}" \
  -v "${WORK_ROOT}:${WORK_ROOT}" \
  ghcr.io/raykholo/prusaslicer:latest \
  prusa-slicer "$@"
