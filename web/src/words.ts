// What each tool's button says, and what its result says when it's done: the same verb in both.

const actions: Record<string, [button: string, done: string]> = {
  merge: ["Merge PDFs", "Merged"],
  split: ["Split PDF", "Split"],
  organize: ["Save the new order", "Pages organized"],
  rotate: ["Rotate pages", "Pages rotated"],
  "remove-pages": ["Remove pages", "Pages removed"],
  "extract-pages": ["Extract pages", "Pages extracted"],
  "page-labels": ["Set page labels", "Page labels set"],
  watermark: ["Add watermark", "Watermark added"],
  stamp: ["Add stamp", "Stamp added"],
  "page-numbers": ["Add page numbers", "Page numbers added"],
  pipeline: ["Run the steps", "Steps done"],
  metadata: ["Save metadata", "Metadata saved"],
  attach: ["Attach files", "Files attached"],
  "extract-attachments": ["Get attached files", "Attached files saved"],
  crop: ["Crop pages", "Pages cropped"],
  "page-size": ["Change page size", "Page size changed"],
  "pages-per-sheet": ["Put pages on sheets", "Pages put on sheets"],
  booklet: ["Make booklet", "Booklet made"],
  redact: ["Redact", "Redacted"],
  protect: ["Add password", "Password added"],
  unlock: ["Remove password", "Password removed"],
  sign: ["Sign PDF", "Signed"],
  "verify-signatures": ["Check signatures", "Signatures checked"],
  sanitize: ["Clean up PDF", "Cleaned up"],
  "fill-form": ["Fill in form", "Form filled in"],
  flatten: ["Flatten PDF", "Flattened"],
  "html-to-pdf": ["Convert to PDF", "Converted"],
  "office-to-pdf": ["Convert to PDF", "Converted"],
  ocr: ["Read the text", "Text added"],
  "pdf-to-text": ["Get text", "Text extracted"],
  info: ["Show info", "File info"],
};

export function buttonLabel(id: string, fallback: string): string {
  return actions[id]?.[0] ?? fallback;
}

export function doneLabel(id: string, report: Record<string, unknown> = {}): string {
  if (id === "ocr" && report.words === 0) {
    return report.pages === 0 ? "Nothing to read" : "No text found";
  }

  return actions[id]?.[1] ?? "Done";
}

export function plural(count: number, one: string, many = `${one}s`): string {
  return `${count} ${count === 1 ? one : many}`;
}
