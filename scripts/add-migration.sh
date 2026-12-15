#!/usr/bin/env bash
# Adds an EF Core migration with the same name for every database provider (D-014), using the
# dotnet-ef tool inside the official .NET SDK container, and copies the generated files back
# into the working tree. Build output stays in the container.
#
# Usage: scripts/add-migration.sh <MigrationName>    (PascalCase, e.g. AddMerchants)
set -euo pipefail

name="${1:-}"
if [[ ! "$name" =~ ^[A-Z][A-Za-z0-9]*$ ]]; then
  echo "Usage: scripts/add-migration.sh <MigrationName>   (PascalCase, e.g. AddMerchants)" >&2
  exit 1
fi

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
sdk_version="$(grep -oE '"version": *"[0-9]+\.[0-9]+' "$repo_root/global.json" | grep -oE '[0-9]+\.[0-9]+$')"

# MSYS_NO_PATHCONV stops Git Bash on Windows from rewriting the container paths.
MSYS_NO_PATHCONV=1 docker run --rm \
  -v "$repo_root:/repo" \
  -e MIGRATION_NAME="$name" \
  "mcr.microsoft.com/dotnet/sdk:$sdk_version" \
  bash -c '
    set -euo pipefail
    mkdir /work
    tar -C /repo --exclude=./.git --exclude=./.vs --exclude="*/bin" --exclude="*/obj" -cf - . | tar -C /work -xf -
    cd /work
    dotnet tool restore
    dotnet restore
    project=src/PaymentOrchestrator.Infrastructure
    for provider in SqlServer Postgres; do
      dotnet ef migrations add "$MIGRATION_NAME" --project "$project" \
        --context "${provider}DbContext" --output-dir "Persistence/$provider/Migrations"
      mkdir -p "/repo/$project/Persistence/$provider/Migrations"
      cp -r "$project/Persistence/$provider/Migrations/." "/repo/$project/Persistence/$provider/Migrations/"
    done
  '
