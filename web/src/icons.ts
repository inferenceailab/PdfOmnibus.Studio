// Line icons for the tools, drawn on a 24 by 24 grid: a sheet of paper and what the tool does to it.

const sheet = "M6 3h8l4 4v14H6z";

const paths: Record<string, string[]> = {
  merge: ["M3 4h6v8H3z", "M15 4h6v8h-6z", "M6 12v2l6 4 6-4v-2", "M12 18v3"],
  split: ["M9 3h6v8H9z", "M12 11v2", "M12 13l-6 4", "M12 13l6 4", "M3 17h6v4H3z", "M15 17h6v4h-6z"],
  organize: ["M3 3h7v8H3z", "M14 3h7v8h-7z", "M3 13h7v8H3z", "M14 13h7v8h-7z"],
  rotate: [sheet, "M20 12a8 8 0 0 0-3-6.2", "M17 3v3h-3"],
  "remove-pages": [sheet, "M9 14h6"],
  "extract-pages": [sheet, "M12 10v7", "M9 14l3 3 3-3"],
  "page-labels": [sheet, "M9 11h2", "M9 15h6", "M14 11h1"],
  watermark: [sheet, "M8 17l8-8", "M10 17l6-6"],
  stamp: [sheet, "M9 9h6v4H9z", "M8 16h8"],
  "page-numbers": [sheet, "M11 16h2", "M12 13v-1"],
  pipeline: ["M4 6h6v5H4z", "M14 13h6v5h-6z", "M10 8.5h4v7", "M12 13.5l2 2 2-2"],
  metadata: [sheet, "M9 10h6", "M9 13h6", "M9 16h3", "M15 16h0"],
  attach: [sheet, "M14 10l-4 4a1.5 1.5 0 0 0 2 2l5-5a3 3 0 0 0-4-4l-5 5"],
  "extract-attachments": [sheet, "M12 10v7", "M9 14l3 3 3-3", "M9 8h6"],
  crop: ["M7 3v14h14", "M3 7h14v14"],
  "page-size": ["M4 6h10v14H4z", "M14 4h6v6", "M20 4l-6 6"],
  "pages-per-sheet": ["M3 5h18v14H3z", "M12 5v14", "M5 8h5", "M14 8h5"],
  booklet: ["M12 6c-2-1.5-5-2-8-2v14c3 0 6 .5 8 2 2-1.5 5-2 8-2V4c-3 0-6 .5-8 2z", "M12 6v14"],
  redact: [sheet, "M8 10h8v3H8z", "M8 16h5"],
  protect: ["M6 11h12v10H6z", "M9 11V8a3 3 0 0 1 6 0v3", "M12 15v2"],
  unlock: ["M6 11h12v10H6z", "M9 11V8a3 3 0 0 1 5.8-1", "M12 15v2"],
  sign: [sheet, "M8 17c1.5-3 2.5-3 3 0s2-1 3-2 1.5 1 2 2"],
  "verify-signatures": [sheet, "M9 14l2 2 4-4"],
  sanitize: [sheet, "M9 12l6 6", "M15 12l-6 6"],
  "fill-form": [sheet, "M9 10h6", "M9 14h6", "M9 18h3"],
  flatten: ["M4 8l8-4 8 4-8 4z", "M4 12l8 4 8-4", "M4 16l8 4 8-4"],
  "html-to-pdf": [sheet, "M10 11l-2 2.5 2 2.5", "M14 11l2 2.5-2 2.5"],
  "office-to-pdf": [sheet, "M9 10h6v7H9z", "M9 13.5h6", "M12 10v7"],
  ocr: [sheet, "M9 11h6", "M9 14h6", "M9 17h3", "M4 9V5h4", "M20 9V5h-4"],
  "pdf-to-text": [sheet, "M9 10h6", "M12 10v8"],
  info: [sheet, "M12 11v6", "M12 8v.5"],
};

export function toolIcon(id: string): string[] {
  return paths[id] ?? [sheet];
}

export const glyphs = {
  back: ["M15 5l-7 7 7 7"],
  up: ["M6 15l6-6 6 6"],
  down: ["M6 9l6 6 6-6"],
  close: ["M6 6l12 12", "M18 6L6 18"],
  turnLeft: ["M4 12a8 8 0 1 0 3-6.2", "M7 3v3h3"],
  turnRight: ["M20 12a8 8 0 1 1-3-6.2", "M17 3v3h-3"],
  upload: ["M12 16V4", "M7 9l5-5 5 5", "M4 16v4h16v-4"],
  check: ["M5 12l5 5 9-10"],
  warning: ["M12 4l9 16H3z", "M12 10v4", "M12 17v.5"],
};
