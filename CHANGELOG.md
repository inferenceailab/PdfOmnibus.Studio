# Changelog

## 0.2.0 (unreleased)

- Office to PDF: Word (.docx, .doc), Excel (.xlsx, .xls), PowerPoint (.pptx, .ppt), OpenDocument (.odt, .ods, .odp),
  RTF and CSV files, with LibreOffice. A CSV file is split by the separator its first line uses. Optionally, each
  spreadsheet sheet on one page. Each file goes only to the reader its type names; macros, embedded objects, link
  updates and web addresses are off.
- A second Docker image, `ghcr.io/inferenceailab/pdfomnibus-studio:full` (about 1 GB), with LibreOffice and fonts
  with the widths of Calibri, Cambria, Arial and Times New Roman. In the small image, tools that need a program it
  doesn't have are listed as not on this server, and the API answers 501 with where to get them.
- Settings `Studio__Soffice` and `Studio__ProgramTimeoutSeconds`. Outside programs are stopped when the caller goes away.

## 0.1.0 (2026-12-18)

The first version: a web app and HTTP API on PdfOmnibus 2.1.0, in one Docker image for amd64 and arm64 at
`ghcr.io/inferenceailab/pdfomnibus-studio`, with a build provenance attestation.

- Pages: merge, split, organize pages, rotate, remove pages, extract pages, page labels.
- Security: redact, add a password, remove a password, sign with a certificate, check signatures, clean up.
- Edit: watermark, stamp, page numbers. Text Helvetica lacks comes from the fallback fonts; stamps and numbers go
  where the page shows them, on turned and cropped pages too.
- Metadata: title, author, subject, keywords and creator, filled in from the file; emptying one removes it.
- Attachments: attach several files at once (replacing one of the same name); get attached files as a ZIP file
  with safe names.
- An option that takes a file can take several, sent in the same field.
- Layout: crop (to the content or by margins, on the edges a turned page shows), page size, pages per sheet,
  booklet (bound on the left or right). New sheets keep form fields and comments drawn in, and the metadata.
- Forms: fill in a form, flatten. Values in Chinese, Japanese, Korean, Greek or Cyrillic are drawn in a fallback font
  (`Studio__FallbackFonts`; the Docker image has WenQuanYi Micro Hei), so they can be flattened too.
- Convert: HTML to PDF, PDF to text, PDF info.
- Automate: several tools in a row, up to 10, in one request; checked before any runs. In the web app, steps are
  added, ordered and set up on one page.
