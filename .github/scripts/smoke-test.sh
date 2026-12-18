#!/usr/bin/env bash
# Starts a Studio image and checks it: the health endpoint, the web app, HTML to PDF and that PDF back to text, and a
# non-root user. The full image must also turn a CSV file into a PDF with LibreOffice and read a page with Tesseract;
# the small one must say it can't (501). CI runs it on the images it builds; a release runs it on the published images, on amd64 and arm64.
#
#   bash .github/scripts/smoke-test.sh pdfomnibus-studio:ci slim
#   bash .github/scripts/smoke-test.sh pdfomnibus-studio:full full
set -eu
image="$1"
target="${2:-slim}"
memory=512m
[ "$target" = full ] && memory=1g
cd "$(mktemp -d)"
docker run --detach --name studio --publish 8080:8080 --memory "$memory" "$image"
echo "Testing the $target image $image on $(docker inspect --format '{{.Os}}/{{.Architecture}}' "$image")"
for i in $(seq 1 30); do curl --silent --fail http://localhost:8080/api/health && break; sleep 1; done
curl --silent --fail http://localhost:8080/ | grep --quiet '<div id="app">'
printf '<!DOCTYPE html><html><body><h1>Smoke test</h1></body></html>' > smoke.html
curl --silent --fail --output smoke.pdf --form "files=@smoke.html;type=text/html" http://localhost:8080/api/tools/html-to-pdf
curl --silent --fail --form "files=@smoke.pdf;type=application/pdf" http://localhost:8080/api/tools/pdf-to-text | grep --quiet "Smoke test"
test "$(docker inspect --format '{{.Config.User}}' "$image")" != ""

printf 'Fruit;Count\nApples;12\n' > smoke.csv
if [ "$target" = full ]; then
  curl --silent --fail --output office.pdf --form "files=@smoke.csv" http://localhost:8080/api/tools/office-to-pdf
  curl --silent --fail --form "files=@office.pdf;type=application/pdf" http://localhost:8080/api/tools/pdf-to-text | grep --quiet "Apples"
  echo "LibreOffice converted a CSV file"
  curl --silent --fail --dump-header ocr.headers --output ocr.pdf --form "files=@smoke.pdf;type=application/pdf" --form redo=all http://localhost:8080/api/tools/ocr
  tr -d '\r' < ocr.headers | sed -n 's/^x-tool-report: //Ip' | base64 --decode | tee ocr.json
  echo
  grep --quiet '"pages":1,' ocr.json
  grep --quiet -v '"words":0,' ocr.json
  echo "Tesseract read a page"
else
  test "$(curl --silent --output /dev/null --write-out '%{http_code}' --form "files=@smoke.csv" http://localhost:8080/api/tools/office-to-pdf)" = 501
  test "$(curl --silent --output /dev/null --write-out '%{http_code}' --form "files=@smoke.pdf" http://localhost:8080/api/tools/ocr)" = 501
fi
echo "Studio started and converted files"
