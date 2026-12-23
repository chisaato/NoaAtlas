#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
CLI_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
OUT_DIR="${1:-${DIST_DIR:-${CLI_DIR}/dist}}"

mkdir -p "${OUT_DIR}"
OUT_DIR="$(cd "${OUT_DIR}" && pwd)"

VERSION="${VERSION:-$(git -C "${CLI_DIR}" describe --tags --always --dirty 2>/dev/null || echo "dev")}"
COMMIT="${COMMIT:-$(git -C "${CLI_DIR}" rev-parse --short HEAD 2>/dev/null || echo "unknown")}"
DATE="${DATE:-$(date -u +"%Y-%m-%dT%H:%M:%SZ")}"

LDFLAGS="-s -w -X noa-atlas/cli/internal/cli.Version=${VERSION} -X noa-atlas/cli/internal/cli.Commit=${COMMIT} -X noa-atlas/cli/internal/cli.Date=${DATE}"

TARGETS=(
  "linux/amd64"
  "linux/arm64"
  "darwin/amd64"
  "darwin/arm64"
  "windows/amd64"
  "windows/arm64"
)

rm -f "${OUT_DIR}/SHA256SUMS"
ARTIFACTS=()

echo "Building atlas ${VERSION} (${COMMIT}, ${DATE}) into ${OUT_DIR}"
for target in "${TARGETS[@]}"; do
  goos="${target%/*}"
  goarch="${target#*/}"
  ext=""
  if [[ "${goos}" == "windows" ]]; then
    ext=".exe"
  fi
  bin_name="atlas-${goos}-${goarch}${ext}"
  echo "  -> ${bin_name}"
  (
    cd "${CLI_DIR}"
    CGO_ENABLED=0 GOOS="${goos}" GOARCH="${goarch}" \
      go build -trimpath -ldflags "${LDFLAGS}" -o "${OUT_DIR}/${bin_name}" ./cmd/atlas
  )
  ARTIFACTS+=("${bin_name}")
done

(
  cd "${OUT_DIR}"
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "${ARTIFACTS[@]}" > SHA256SUMS
  elif command -v shasum >/dev/null 2>&1; then
    shasum -a 256 "${ARTIFACTS[@]}" > SHA256SUMS
  else
    echo "error: neither sha256sum nor shasum found" >&2
    exit 1
  fi
)

echo "Done. Checksums written to ${OUT_DIR}/SHA256SUMS"
