# PdfOmnibus Studio

PDF tools in the browser, on your own server: merge, split, reorder, redact, sign, fill in forms, convert HTML and more.
Studio is a small ASP.NET Core app built on the [PdfOmnibus](https://github.com/inferenceailab/PdfOmnibus) library.
It has no accounts, no usage limits and no telemetry, and it keeps files in memory only for as long as a request takes.

![The tool list](docs/home.png)

## Run it

```sh
docker run --rm -p 8080:8080 ghcr.io/inferenceailab/pdfomnibus-studio
```

Then open http://localhost:8080. The image is for amd64 and arm64, is about 200 MB and uses about 50 MB of memory when
idle. It runs as a non-root user on the chiseled .NET runtime image, which has no shell.

The tags are `latest`, each version (`0.1.0`), and each minor version (`0.1`), which moves to its newest fix. Every
image comes with a build provenance attestation, which shows it was built from this repository by its CI:

```sh
gh attestation verify oci://ghcr.io/inferenceailab/pdfomnibus-studio:0.1.0 --repo inferenceailab/PdfOmnibus.Studio
```

For Office to PDF and OCR, run the full image instead. It adds LibreOffice and fonts that stand in for Calibri,
Cambria, Arial and Times New Roman with the same widths, and Tesseract with English, German, French, Spanish, Italian,
Portuguese and Dutch. It is about 1 GB, runs on Ubuntu rather than the chiseled image, still
as a non-root user, and uses about 200 MB of memory while LibreOffice converts a file (two at a time at most). Its tags end in `-full` (`0.2.0-full`,
`0.2-full`), and `full` is the newest:

```sh
docker run --rm -p 8080:8080 ghcr.io/inferenceailab/pdfomnibus-studio:full
```

In the small image, tools that need these programs are listed as not on this server, and the API answers 501.

For more OCR languages, build on the full image with Ubuntu's `tesseract-ocr-*` packages; Studio offers every
language Tesseract has:

```dockerfile
FROM ghcr.io/inferenceailab/pdfomnibus-studio:full
USER root
RUN apt-get update && apt-get install --yes --no-install-recommends tesseract-ocr-pol tesseract-ocr-jpn && rm -rf /var/lib/apt/lists/*
USER $APP_UID
```

To build the images yourself: `docker build -t pdfomnibus-studio .`, and `--target full` for the full one.

## Tools

| Category | Tools |
| --- | --- |
| Pages | Merge, split, organize pages (drag thumbnails, turn, take out), rotate, remove pages, extract pages, page labels |
| Edit | Watermark (text or image), stamp (text or image, with the page number and date), page numbers, metadata, attach files, get attached files |
| Layout | Crop (to the content or by margins), page size, pages per sheet, booklet |
| Security | Redact, add a password, remove a password, sign with a certificate, check signatures, clean up |
| Forms | Fill in a form, flatten |
| Convert | HTML to PDF, Office to PDF (Word, Excel, PowerPoint, OpenDocument, RTF, CSV; full image), make searchable (OCR; full image), PDF to text, PDF info |
| Automate | Several tools in a row, such as crop, then number the pages, then add a password |

![Redaction: areas drawn on the page and text to remove](docs/redact.png)

Some tools do more than the same tool elsewhere:

- **Redact** removes the text, image parts and vector shapes under each mark from the file, along with metadata,
  bookmarks and form fields that hold the text. Then it opens the result and searches it for every term you listed,
  and says whether any is still there.
- **Fill in a form** draws Chinese, Japanese, Korean, Greek and Cyrillic values in a fallback font when the form's own
  font lacks the characters, so they show the same in every viewer and can be flattened. Text that runs right to left
  or needs shaping (Arabic, Hebrew, Devanagari, Thai) is left to viewers: Studio says which field it is, and refuses to
  flatten that form, because the value would be lost.
- **Check signatures** reports whether each signature is intact, what changed after signing, the timestamp and whether
  the certificate leads to a trusted root.
- **Page labels** sets the numbers viewers show, such as i, ii, iii for a preface and 1, 2, 3 after it.

## API

Every tool is also an HTTP endpoint. `GET /api/tools` lists the tools with their options. `POST /api/tools/{id}` runs
one: send the files as `files` fields of a multipart form, and the options as further fields.

```sh
curl -F files=@a.pdf -F files=@b.pdf http://localhost:8080/api/tools/merge -o merged.pdf
curl -F files=@report.pdf -F terms=$'Jane Example\n555-0142' http://localhost:8080/api/tools/redact -o redacted.pdf
```

The response body is the result: a PDF, a ZIP file, JSON or text. What the tool did, such as how many characters a
redaction removed, comes as base64-encoded JSON in the `X-Tool-Report` header. Problems come as
[problem details](https://www.rfc-editor.org/rfc/rfc9457) with status 400 (a problem with the request or the file),
413 (too large), 422 (a file PdfOmnibus can't process) or 503 (too many requests at once).

The `pipeline` tool runs up to 10 tools in a row in one request, each on what the one before made. `steps` lists them
with their options; a file an option takes goes in a field named `step{n}.{option}`, counting from 1. Every step is
checked before the first runs. Tools that give a ZIP file, JSON or text can only be last, and merge only first.

```sh
curl -F files=@report.pdf http://localhost:8080/api/tools/pipeline -o out.pdf \
  -F 'steps=[{"tool":"crop"},{"tool":"stamp","options":{"kind":"image"}},{"tool":"protect","options":{"userPassword":"s3cret"}}]' \
  -F step2.image=@logo.png
```

The report lists each step with its own report.

## Settings

Set these as environment variables, such as `-e Studio__MaxUploadMegabytes=250` for `docker run`.

| Setting | Default | What it sets |
| --- | --- | --- |
| `Studio__MaxUploadMegabytes` | 100 | The size of one request, all files together |
| `Studio__MaxPages` | 5000 | The pages of any one file |
| `Studio__MaxConcurrentJobs` | the number of CPUs, at least 2 | Tools running at the same time |
| `Studio__MaxQueuedJobs` | 50 | Requests waiting for a free slot; more get status 503 |
| `Studio__MaxOcrPages` | 200 | The pages OCR reads in one request |
| `Studio__ProgramTimeoutSeconds` | 180 | How long one run of LibreOffice, or reading one page with Tesseract, may take before it is stopped |
| `Studio__Soffice`, `Studio__Tesseract`, `Studio__Pdftoppm` | `soffice`, `tesseract`, `pdftoppm` | The programs, by name on the `PATH` or by full path. Without one, the tools that need it are listed as unavailable |
| `Studio__FallbackFonts__0`, `__1`, … | WenQuanYi Micro Hei in the Docker image, none otherwise | Font files (.ttf, .otf, .ttc) for form field values Helvetica can't show, such as Chinese, Japanese, Korean, Greek or Cyrillic text. Each value takes the first font with all its characters. Without one, such values are left to PDF viewers and can't be flattened. Text that runs right to left or needs shaping (Arabic, Hebrew, Devanagari, Thai) is always left to viewers. |

## Security

- Uploaded files stay in memory and are gone when the response is sent. Nothing is written to disk or logged, apart
  from the type of an unexpected error. Office to PDF and OCR are the exception: LibreOffice, pdftoppm and Tesseract
  read and write files, in a folder of the request's own that only the server's user can open, deleted when the
  request ends. To keep those
  off the disk too, give the container a memory-backed `/tmp`: `--tmpfs /tmp`.
- Office to PDF hands each file only to the reader its type names (a .docx file to the Word reader, never to
  another), after checking that it starts the way that type does. LibreOffice starts with a new profile for each file
  in which macros, Python and embedded objects are off and links aren't updated, and every web address a document
  names goes to a proxy that isn't there. Tests check that a picture linked by URL or by path on the server doesn't
  reach the PDF. LibreOffice gets none of the server's environment variables, and is stopped after
  `Studio__ProgramTimeoutSeconds` or when the caller goes away. LibreOffice is a large program that reads many old
  formats: run the full image only where you need it.
- HTML to PDF loads nothing from the network or the disk: every image, font and stylesheet named by URL goes through
  a loader that gives none. An image by URL stops the conversion; fonts and stylesheets by URL are left out with a
  warning. Use `data:` URLs instead.
- Studio has no sign-in. To expose it beyond your own network, put it behind a reverse proxy that handles
  authentication and TLS.
- The pages send a strict Content Security Policy and load no third-party scripts, fonts or images.

To report a vulnerability, see [SECURITY.md](SECURITY.md).

## Develop

You need the .NET 10 SDK and Node.js 24 or later.

```sh
dotnet run --project src/Studio          # the server, on http://localhost:5380
cd web && npm install && npm run dev     # the web app, on http://localhost:5173, sends /api to the server
dotnet test                              # the server's tests
```

Tests that need LibreOffice, Tesseract or pdftoppm run when the program is on the `PATH`, and are skipped otherwise;
CI runs them with all three.

`npm run build` type-checks the web app and builds it into `src/Studio/wwwroot`, where the server serves it from.

To release a version: set `Version` in `Directory.Build.props`, give it a dated section in `CHANGELOG.md`, merge, then
push the tag (`git tag v0.1.0 && git push origin v0.1.0`). CI then publishes both images and creates the GitHub
release.

## License

MIT. See [LICENSE](LICENSE). The web app bundles [PDF.js](https://github.com/mozilla/pdf.js) (Apache 2.0) and the
[Atkinson Hyperlegible](https://www.brailleinstitute.org/freefont/) fonts (SIL Open Font License 1.1). The Docker
image adds [WenQuanYi Micro Hei](https://sourceforge.net/projects/wqy/) (Apache 2.0) from Ubuntu's
`fonts-wqy-microhei` package, with its copyright file in `/usr/share/doc/fonts-wqy-microhei/`.
