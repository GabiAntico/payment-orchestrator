#!/usr/bin/env bash
# Runs the same checks as CI (format, build, tests) inside the official .NET SDK container,
# on a copy of the working tree. Useful when the host cannot run freshly built binaries
# (for example, Windows with Smart App Control enforced) or to reproduce CI exactly.
#
# Integration tests start their database with Testcontainers, so the container gets the host's
# Docker socket and reaches the containers it starts through the host (D-014).
#
# Usage: scripts/check-in-docker.sh
#        TEST_DATABASE_PROVIDER=Postgres scripts/check-in-docker.sh   (integration tests on PostgreSQL, D-045)
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
sdk_version="$(grep -oE '"version": *"[0-9]+\.[0-9]+' "$repo_root/global.json" | grep -oE '[0-9]+\.[0-9]+$')"

# MSYS_NO_PATHCONV stops Git Bash on Windows from rewriting the container paths.
MSYS_NO_PATHCONV=1 docker run --rm \
  -v "$repo_root:/repo:ro" \
  -v /var/run/docker.sock:/var/run/docker.sock \
  --add-host=host.docker.internal:host-gateway \
  -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal \
  -e TEST_DATABASE_PROVIDER \
  "mcr.microsoft.com/dotnet/sdk:$sdk_version" \
  bash -c '
    set -euo pipefail
    mkdir /work
    tar -C /repo --exclude=./.git --exclude=./.vs --exclude="*/bin" --exclude="*/obj" -cf - . | tar -C /work -xf -
    cd /work
    dotnet restore
    dotnet format --verify-no-changes --no-restore
    dotnet build --no-restore --configuration Release
    dotnet test --no-build --configuration Release
  '
