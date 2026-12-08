#!/bin/sh
set -eu
root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
if command -v cygpath >/dev/null 2>&1; then
    root=$(cygpath -m "$root")
    export MSYS_NO_PATHCONV=1
fi
: "${DEPLOY_ENV:?Set DEPLOY_ENV to an absolute environment-file path}"
exec docker compose --project-directory "$root" --env-file "$DEPLOY_ENV" -f "$root/compose.production.yaml" "$@"
