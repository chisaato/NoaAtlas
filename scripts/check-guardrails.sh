#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"

DEFAULT_MAX_LINES=800
WARN_MAX_LINES=760
declare -A RATCHET_LIMITS=(
  ["frontend/app/pages/index.vue"]=1120
)

failed=0

echo "[guardrails] Checking non-generated source file line counts (warn >= ${WARN_MAX_LINES}, default <= ${DEFAULT_MAX_LINES})..."
for path in "${!RATCHET_LIMITS[@]}"; do
  echo "  note: legacy ratchet ${path} <= ${RATCHET_LIMITS[$path]} (ratchet-only: must only decrease)"
done

check_file_lines() {
  local file="$1"
  local rel="${file#./}"
  local lines
  lines="$(wc -l < "$file" | tr -d '[:space:]')"
  local limit="${RATCHET_LIMITS[$rel]:-$DEFAULT_MAX_LINES}"

  if (( lines > limit )); then
    echo "  FAIL: ${rel} has ${lines} lines (limit: ${limit})" >&2
    failed=1
  elif [[ -z "${RATCHET_LIMITS[$rel]:-}" ]] && (( lines >= WARN_MAX_LINES )); then
    echo "  WARN: ${rel} has ${lines} lines (warn >= ${WARN_MAX_LINES}, limit: ${limit})"
  fi
}

while IFS= read -r -d '' file; do
  check_file_lines "$file"
done < <(find ./src -type f -name '*.cs' ! -path '*/Data/Migrations/*' ! -path '*/obj/*' ! -path '*/bin/*' -print0)

while IFS= read -r -d '' file; do
  check_file_lines "$file"
done < <(find ./cli -type f -name '*.go' ! -name '*.gen.go' ! -name '*_test.go' -print0)

while IFS= read -r -d '' file; do
  check_file_lines "$file"
done < <(find ./frontend/app -type f \( -name '*.ts' -o -name '*.vue' -o -name '*.css' \) ! -name 'api.gen.ts' -print0)

echo "[guardrails] Checking for cross-file C# partial class declarations in src/..."
declare -A PARTIAL_FILES=()

while IFS= read -r -d '' file; do
  rel="${file#./}"
  while IFS= read -r class_name; do
    [[ -z "$class_name" ]] && continue
    if [[ -z "${PARTIAL_FILES[$class_name]:-}" ]]; then
      PARTIAL_FILES[$class_name]="$rel"
    elif [[ ",${PARTIAL_FILES[$class_name]}," != *",${rel},"* ]]; then
      PARTIAL_FILES[$class_name]="${PARTIAL_FILES[$class_name]},${rel}"
    fi
  done < <(
    sed -nE 's/^[[:space:]]*(public|internal|private|protected|file|sealed|abstract|static|[[:space:]])*partial[[:space:]]+class[[:space:]]+([A-Za-z_][A-Za-z0-9_]*).*/\2/p' "$file"
  )
done < <(find ./src -type f -name '*.cs' ! -path '*/Data/Migrations/*' ! -path '*/obj/*' ! -path '*/bin/*' -print0)

for class_name in "${!PARTIAL_FILES[@]}"; do
  files="${PARTIAL_FILES[$class_name]}"
  if [[ "$files" == *","* ]]; then
    echo "  FAIL: cross-file partial class '${class_name}' found in multiple files: ${files}" >&2
    failed=1
  fi
done

if (( failed != 0 )); then
  echo "[guardrails] FAILED" >&2
  exit 1
fi

echo "[guardrails] PASSED"
