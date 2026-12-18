# Security

## Reporting a vulnerability

Please don't open a public issue. Report it privately on GitHub: on the repository's **Security** tab, choose
**Report a vulnerability**, or go to https://github.com/inferenceailab/PdfOmnibus.Studio/security/advisories/new. The
report and the answer stay private until a fix is released.

Useful to include: the version or commit, a file or request that shows the problem, and what happens.

## What counts

For example:

- a request or file that makes Studio crash, hang, or use unbounded memory, CPU or disk;
- a way to make Studio read local files or reach other servers, for example through HTML to PDF, or through a
  document Office to PDF converts in the full image;
- a document that makes LibreOffice run a macro or other code in the full image, or a PDF that makes pdftoppm or
  Tesseract do so when OCR reads it;
- uploaded files or their content showing up on disk, in logs, or in another user's response;
- redaction that leaves removed text, images or metadata readable in the result;
- signature checks that report a changed or wrongly signed file as valid;
- script injection into the web app, or a way around its Content Security Policy.

Problems in the PdfOmnibus library itself go to https://github.com/inferenceailab/PdfOmnibus/security/advisories/new.

## Supported versions

Fixes go into the latest release.
