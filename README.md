# PdfOmnibus Studio

PDF tools in the browser, on your own server: merge, split, reorder, redact, sign, fill in forms, convert HTML and more.
Studio is a small ASP.NET Core app built on the [PdfOmnibus](https://github.com/inferenceailab/PdfOmnibus) library.
It has no accounts, no usage limits and no telemetry, and it keeps files in memory only for as long as a request takes.

![The tool list](docs/home.png)

## Run it

```sh
docker build -t pdfomnibus-studio .
docker run --rm -p 8080:8080 pdfomnibus-studio
```

Then open http://localhost:8080. The image is about 200 MB and uses about 50 MB of memory when idle. It runs as a
non-root user on the chiseled .NET runtime image, which has no shell.

## Tools

| Category | Tools |
| --- | --- |
| Pages | Merge, split, organize pages (drag thumbnails, turn, take out), rotate, remove pages, extract pages, page labels |
| Security | Redact, add a password, remove a password, sign with a certificate, check signatures, clean up |
| Forms | Fill in a form, flatten |
| Convert | HTML to PDF, PDF to text, PDF info |

![Redaction: areas drawn on the page and text to remove](docs/redact.png)

Some tools do more than the same tool elsewhere:

- **Redact** removes the text, image parts and vector shapes under each mark from the file, along with metadata,
  bookmarks and form fields that hold the text. Then it opens the result and searches it for every term you listed,
  and says whether any is still there.
- **Fill in a form** works with any language the form's font can show. When the font lacks a character (Chinese text
  in a form set in Helvetica, for example), Studio says which field it is. It refuses to flatten that form, because the
  value would be lost.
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

## Settings

Set these as environment variables, such as `-e Studio__MaxUploadMegabytes=250` for `docker run`.

| Setting | Default | What it limits |
| --- | --- | --- |
| `Studio__MaxUploadMegabytes` | 100 | The size of one request, all files together |
| `Studio__MaxPages` | 5000 | The pages of any one file |
| `Studio__MaxConcurrentJobs` | the number of CPUs, at least 2 | Tools running at the same time |
| `Studio__MaxQueuedJobs` | 50 | Requests waiting for a free slot; more get status 503 |

## Security

- Uploaded files stay in memory and are gone when the response is sent. Nothing is written to disk or logged, apart
  from the type of an unexpected error.
- HTML to PDF loads nothing from the network or the disk. HTML that refers to an outside resource (a stylesheet,
  an image or a font by URL) is refused. Use `data:` URLs instead.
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

`npm run build` type-checks the web app and builds it into `src/Studio/wwwroot`, where the server serves it from.

## License

MIT. See [LICENSE](LICENSE). The web app bundles [PDF.js](https://github.com/mozilla/pdf.js) (Apache 2.0) and the
[Atkinson Hyperlegible](https://www.brailleinstitute.org/freefont/) fonts (SIL Open Font License 1.1).
