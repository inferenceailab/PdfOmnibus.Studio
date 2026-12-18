#!/usr/bin/env bash
# Prints the OCI labels of an image, one key=value a line: the release puts them on each platform's image as labels
# and on the joined image as annotations, which the registry's page shows. Runs in a tag's workflow.
#
#   bash .github/scripts/image-metadata.sh full
set -eu
case "$1" in
  full) title="PdfOmnibus Studio (full)"; description="PDF tools in the browser, on your own server, with Office to PDF and OCR" ;;
  *) title="PdfOmnibus Studio"; description="PDF tools in the browser, on your own server" ;;
esac
echo "org.opencontainers.image.title=$title"
echo "org.opencontainers.image.description=$description"
echo "org.opencontainers.image.source=$GITHUB_SERVER_URL/$GITHUB_REPOSITORY"
echo "org.opencontainers.image.licenses=MIT"
echo "org.opencontainers.image.version=${GITHUB_REF_NAME#v}"
echo "org.opencontainers.image.revision=$GITHUB_SHA"
