import { ProblemError, runTool, type ToolInfo, type ToolOutput } from "../api";
import { h, type Child } from "../dom";
import { dropArea, notice, optionsForm, resultHead, runner, toolPage, type OptionsForm } from "../ui";
import { buttonLabel, doneLabel, plural } from "../words";

/** Most tools: files on the left, options on the right, the result below. */
export function toolScreen(root: HTMLElement, tool: ToolInfo): void {
  let files: File[] = [];
  const form = optionsForm(tool);
  const results = h("div");
  const { button, status } = runner(buttonLabel(tool.id, tool.name), () => {
    const missing = form.missing();
    if (missing) {
      return Promise.reject(new ProblemError(`Fill in "${missing.label}" first.`, 0));
    }

    return runTool(tool.id, files, form.values(), form.files());
  }, (output) => showResult(tool, output), results);

  const sync = () => {
    button.disabled = files.length < tool.minFiles;
    hint.textContent = files.length < tool.minFiles ? (tool.minFiles > 1 ? `Add at least ${tool.minFiles} files.` : "Add a file first.") : "";
  };
  const hint = h("p", { class: "help" });

  toolPage(
    root,
    tool,
    h(
      "div",
      { class: "workspace" },
      dropArea(tool, (next) => {
        files = next;
        sync();
        void prefill(tool, form, files[0], () => files[0]);
      }),
      h("aside", { class: "panel", "aria-label": "Options" }, form.element, button, hint, status),
    ),
    results,
  );
  sync();
}

/** A tool this server can't run: why, instead of a place to drop files. */
export function unavailableScreen(root: HTMLElement, tool: ToolInfo): void {
  toolPage(root, tool, notice("bad", tool.unavailable ?? "This tool can't run on this server."));
}

/** Fills options such as a title with what the chosen file holds, read by the info tool. */
async function prefill(tool: ToolInfo, form: OptionsForm, file: File | undefined, current: () => File | undefined): Promise<void> {
  if (!tool.options.some((o) => o.prefill)) {
    return;
  }

  form.prefill(null);
  if (!file) {
    return;
  }

  try {
    const output = await runTool("info", [file], {});
    if (current() !== file) {
      return; // Another file was chosen meanwhile.
    }

    form.prefill(JSON.parse(await output.blob.text()) as Record<string, unknown>);
  } catch {
    // The tool itself will say what is wrong with the file.
  }
}

export function showResult(tool: ToolInfo, output: ToolOutput): Child[] {
  const report = output.report ?? {};
  switch (tool.id) {
    case "verify-signatures":
      return signatures(output);
    case "info":
      return info(output);
    case "pdf-to-text":
      return text(output);
    default:
      return resultHead(output, doneLabel(tool.id, report), ...details(tool.id, report));
  }
}

/** Lines that say what a tool did, from its report. */
export function details(id: string, report: Record<string, unknown>): Child[] {
  const warnings = Array.isArray(report.warnings) ? (report.warnings as string[]) : [];
  const lines: Child[] = [];
  if (id === "split" && typeof report.files === "number") {
    lines.push(h("p", {}, `${plural(report.files, "file")} in one ZIP file.`));
  }

  if (id === "page-labels" && Array.isArray(report.firstLabels)) {
    lines.push(h("p", {}, `The pages are now labeled ${(report.firstLabels as string[]).join(", ")}${report.firstLabels.length >= 20 ? ", …" : ""}`));
  }

  if (id === "sign" && typeof report.signer === "string") {
    lines.push(notice("good", `Signed as ${report.signer}. The certificate is valid until ${new Date(String(report.validUntil)).toLocaleDateString()}.`));
  }

  if ((id === "flatten" || id === "fill-form") && typeof report.flattened === "number" && report.flattened > 0) {
    lines.push(h("p", {}, `${plural(report.flattened, "field or comment", "fields and comments")} drawn into the pages.`));
  }

  if (id === "metadata" && Array.isArray(report.changed)) {
    const changed = report.changed as string[];
    lines.push(h("p", {}, changed.length > 0 ? `Changed: ${changed.join(", ")}.` : "Nothing changed: the fields held what the file holds."));
  }

  if (id === "attach" && typeof report.attached === "number") {
    const replaced = typeof report.replaced === "number" && report.replaced > 0 ? `, ${plural(report.replaced, "of them replaces one", "of them replace ones")} with the same name` : "";
    lines.push(h("p", {}, `${plural(report.attached, "file")} attached${replaced}. The PDF now carries ${plural(Number(report.attachments), "file")}.`));
  }

  if (id === "extract-attachments" && Array.isArray(report.files)) {
    lines.push(h("p", {}, `${plural(report.files.length, "file")} in one ZIP file: ${(report.files as string[]).slice(0, 10).join(", ")}${report.files.length > 10 ? ", …" : ""}.`));
  }

  if (id === "pages-per-sheet" && typeof report.sheets === "number") {
    lines.push(h("p", {}, `${plural(report.sheets, "sheet")}.`));
  }

  if (id === "booklet" && typeof report.sheets === "number") {
    const blank = typeof report.blankPages === "number" && report.blankPages > 0 ? ` with ${plural(report.blankPages, "blank page")} at the end` : "";
    lines.push(h("p", {}, `${plural(report.sheets, "sheet")}${blank}. Print on both sides, flipping on the short edge, then fold the stack in half.`));
  }

  if ((id === "watermark" || id === "stamp" || id === "page-numbers" || id === "crop") && typeof report.pages === "number") {
    lines.push(h("p", {}, `On ${plural(report.pages, "page")}.`));
  }

  if (id === "ocr" && report.pages === 0) {
    // No page was read: why is the result itself, not a note under "0 words found".
    return warnings.map((w) => h("p", {}, w));
  }

  if (id === "ocr" && typeof report.pages === "number" && typeof report.words === "number") {
    const skipped = Array.isArray(report.skipped) && report.skipped.length > 0 ? ` ${plural(report.skipped.length, "page")} already had text and ${report.skipped.length === 1 ? "was" : "were"} left as ${report.skipped.length === 1 ? "it was" : "they were"}.` : "";
    lines.push(h("p", {}, `${plural(report.words, "word")} found on ${plural(report.pages, "page")}.${skipped}`));
  }

  if (id === "sanitize" && typeof report.attachmentsBefore === "number" && report.attachmentsBefore > 0) {
    lines.push(h("p", {}, `${plural(report.attachmentsBefore, "attached file")} removed.`));
  }

  if (warnings.length > 0) {
    lines.push(h("div", {}, h("p", {}, "Notes:"), h("ul", {}, warnings.map((w) => h("li", {}, w)))));
  }

  return lines;
}

interface SignatureReport {
  field: string;
  signer?: string;
  issuer?: string;
  signedAt?: string;
  validTo?: string;
  timestamp?: { time: string; verified: boolean };
  intact: boolean;
  unchangedSinceSigning: boolean;
  coverage: string;
  changesAfterSigning: string[];
  trusted?: boolean;
  problems: string[];
}

function signatures(output: ToolOutput): Child[] {
  const container = h("div", { class: "signature-list" });
  void output.blob.text().then((json) => {
    const list = (JSON.parse(json) as { signatures: SignatureReport[] }).signatures;
    if (list.length === 0) {
      container.appendChild(notice("plain", "This PDF has no signatures."));
      return;
    }

    for (const s of list) {
      const good = s.intact && s.unchangedSinceSigning;
      container.appendChild(
        h(
          "article",
          { class: "signature" },
          notice(
            good ? "good" : "bad",
            good ? `Signed by ${s.signer ?? "an unknown signer"}, intact and unchanged since.` : s.intact ? `Signed by ${s.signer ?? "an unknown signer"}; the file changed after signing.` : "This signature doesn't match the file: it was changed or the signature is damaged.",
          ),
          h(
            "dl",
            { class: "facts" },
            h("dt", {}, "Field"),
            h("dd", {}, s.field),
            h("dt", {}, "Issued by"),
            h("dd", {}, s.issuer ?? "Unknown"),
            s.signedAt && [h("dt", {}, "Signed at"), h("dd", {}, new Date(s.signedAt).toLocaleString())],
            s.timestamp && [h("dt", {}, "Timestamp"), h("dd", {}, `${new Date(s.timestamp.time).toLocaleString()}${s.timestamp.verified ? "" : " (not verified)"}`)],
            h("dt", {}, "Trusted signer"),
            h("dd", {}, s.trusted === true ? "Yes: the certificate leads to a trusted root" : s.trusted === false ? "No: the certificate doesn't lead to a root this server trusts" : "Not checked"),
            s.changesAfterSigning.length > 0 && [h("dt", {}, "Changed after"), h("dd", {}, s.changesAfterSigning.join(", "))],
          ),
          s.problems.length > 0 && h("ul", {}, s.problems.map((p) => h("li", {}, p))),
        ),
      );
    }
  });
  return [h("div", { class: "result-head" }, h("h2", { tabindex: -1 }, "Signatures checked")), container];
}

function info(output: ToolOutput): Child[] {
  const facts = h("dl", { class: "facts" });
  void output.blob.text().then((json) => {
    const i = JSON.parse(json) as Record<string, unknown> & { pages: { width: number; height: number; rotation: number }[]; attachments: { name: string; size: number }[] };
    const first = i.pages[0];
    const rows: [string, unknown][] = [
      ["Pages", i.pageCount],
      ["First page size", first ? `${Math.round((first.width / 72) * 25.4)} × ${Math.round((first.height / 72) * 25.4)} mm (${first.width} × ${first.height} points)` : ""],
      ["Title", i.title],
      ["Author", i.author],
      ["Subject", i.subject],
      ["Keywords", i.keywords],
      ["Made with", i.creator],
      ["Written by", i.producer],
      ["Created", i.created && new Date(String(i.created)).toLocaleString()],
      ["Changed", i.modified && new Date(String(i.modified)).toLocaleString()],
      ["Encrypted", i.encrypted ? "Yes" : "No"],
      ["Form fields", i.formFields],
      ["Signatures", i.signatures],
      ["Attached files", i.attachments.length ? i.attachments.map((a) => a.name).join(", ") : "None"],
      ["E-invoice", i.invoice],
    ];
    for (const [label, value] of rows) {
      if (value !== undefined && value !== null && value !== "") {
        facts.append(h("dt", {}, label), h("dd", {}, String(value)));
      }
    }
  });
  return [h("div", { class: "result-head" }, h("h2", { tabindex: -1 }, "File info")), facts];
}

function text(output: ToolOutput): Child[] {
  const pre = h("pre", { class: "output-text", tabindex: 0, "aria-label": "Extracted text" });
  void output.blob.text().then((t) => {
    pre.textContent = t.length > 200_000 ? `${t.slice(0, 200_000)}\n\n[The rest is in the download.]` : t.replaceAll("\f", "\n\n");
  });
  return [...resultHead(output, "Text extracted"), pre];
}
