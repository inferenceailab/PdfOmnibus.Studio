#!/usr/bin/env bash
# Starts a Studio image and checks it: the health endpoint, the web app, HTML to PDF and that PDF back to text, and a
# non-root user. CI runs it on the image it builds; a release runs it on the published image, on amd64 and arm64.
#
#   bash .github/scripts/smoke-test.sh pdfomnibus-studio:ci
set -eu
image="$1"
cd "$(mktemp -d)"
docker run --detach --name studio --publish 8080:8080 --memory 512m "$image"
echo "Testing $image on $(docker inspect --format '{{.Os}}/{{.Architecture}}' "$image")"
for i in $(seq 1 30); do curl --silent --fail http://localhost:8080/api/health && break; sleep 1; done
curl --silent --fail http://localhost:8080/ | grep --quiet '<div id="app">'
printf '<!DOCTYPE html><html><body><h1>Smoke test</h1></body></html>' > smoke.html
curl --silent --fail --output smoke.pdf --form "files=@smoke.html;type=text/html" http://localhost:8080/api/tools/html-to-pdf
curl --silent --fail --form "files=@smoke.pdf;type=application/pdf" http://localhost:8080/api/tools/pdf-to-text | grep --quiet "Smoke test"
test "$(docker inspect --format '{{.Config.User}}' "$image")" != ""
echo "Studio started and converted a file"
