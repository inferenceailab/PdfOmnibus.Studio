#!/usr/bin/env bash
# Prints the release notes for a version: its section of CHANGELOG.md, without the heading, and how to run the image.
#
#   bash .github/scripts/release-notes.sh 0.1.0
set -eu
version="$1"
notes="$(awk -v heading="## $version" '
  /^## / { inside = ($0 == heading || index($0, heading " ") == 1); next }
  inside' "$(dirname "$0")/../../CHANGELOG.md" | sed '/./,$!d')"
test -n "$notes" || { echo "CHANGELOG.md has no section for $version" >&2; exit 1; }
printf '%s\n\nRun it:\n\n```sh\ndocker run --rm -p 8080:8080 ghcr.io/inferenceailab/pdfomnibus-studio:%s\n```\n\nWith Office to PDF and OCR, in a larger image:\n\n```sh\ndocker run --rm -p 8080:8080 ghcr.io/inferenceailab/pdfomnibus-studio:%s-full\n```\n' "$notes" "$version" "$version"
