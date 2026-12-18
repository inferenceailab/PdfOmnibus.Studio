// Pieces every screen uses: the top bar, the tool heading, the file drop area, the options form, and results.

import { ProblemError, runTool, type ToolInfo, type ToolOption, type ToolOutput } from "./api";
import { download, formatBytes, h, icon, replace, type Child } from "./dom";
import { glyphs, toolIcon } from "./icons";
import { openPdf, previewProblem, renderPage } from "./pdf";

export function topBar(): HTMLElement {
  return h(
    "header",
    { class: "top" },
    h("a", { class: "brand", href: "#/" }, logo(), "PdfOmnibus Studio"),
    h(
      "nav",
      { "aria-label": "About" },
      h("a", { href: "/api/tools" }, "API"),
      h("a", { href: "https://github.com/inferenceailab/PdfOmnibus.Studio", rel: "noopener" }, "Source"),
    ),
  );
}

function logo(): SVGSVGElement {
  const svg = icon(["M8 6h12v15H8z", "M2 6h4", "M8 1v3", "M22 6h4", "M20 1v3", "M11 11h6", "M11 14h6", "M11 17h4"], "logo");
  svg.setAttribute("viewBox", "0 0 28 24");
  svg.querySelectorAll("path").forEach((path, i) => {
    path.setAttribute("fill", "none");
    path.setAttribute("stroke-width", "1.6");
    path.setAttribute("stroke-linecap", "round");
    path.setAttribute("stroke", i >= 1 && i <= 4 ? "#c4122f" : "#18202b");
  });
  return svg;
}

/** The page frame of a tool: back link, icon, name and description, then the screen's own content. */
export function toolPage(root: HTMLElement, tool: ToolInfo, ...content: Child[]): void {
  replace(
    root,
    h(
      "div",
      { class: "shell" },
      topBar(),
      h("a", { class: "back", href: "#/" }, icon(glyphs.back), "All tools"),
      h("div", { class: "heading" }, icon(toolIcon(tool.id)), h("div", {}, h("h1", { tabindex: -1 }, tool.name), h("p", {}, tool.description))),
      h("main", {}, ...content),
    ),
  );
}

export function problemBox(error: unknown): HTMLElement {
  const message = error instanceof ProblemError ? error.message : error instanceof Error ? `Something went wrong in the page: ${error.message}` : "Something went wrong.";
  return h("div", { class: "problem", role: "alert" }, message);
}

export function notice(kind: "good" | "bad" | "plain", text: Child, ...more: Child[]): HTMLElement {
  return h("div", { class: `notice ${kind === "plain" ? "" : kind}` }, icon(kind === "bad" ? glyphs.warning : glyphs.check), h("div", {}, text, ...more));
}

/** The light table: drop files on it or choose them. Calls back with the whole list whenever it changes. */
export function dropArea(tool: ToolInfo, onChange: (files: File[]) => void, options: { listFiles?: boolean } = {}): HTMLElement {
  const multiple = tool.maxFiles > 1;
  const accept = tool.fileTypes;
  const kind = tool.accepts === "html" ? "an HTML file" : tool.accepts === "office" ? "a Word, Excel or PowerPoint file" : multiple ? "PDFs" : "a PDF";
  let files: File[] = [];

  const input = h("input", { type: "file", accept, multiple, class: "visually-hidden", id: `${tool.id}-files` });
  const table = h("section", { class: "light-table marks", "aria-label": "Files" });

  const choose = (label: string, quiet: boolean) =>
    h("label", { class: quiet ? "button quiet" : "button", for: input.id }, label);

  const set = (next: File[]) => {
    files = multiple ? next.slice(0, tool.maxFiles) : next.slice(-1);
    draw();
    onChange(files);
  };

  const draw = () => {
    if (files.length === 0 || options.listFiles === false) {
      replace(
        table,
        input,
        files.length === 0
          ? h("div", { class: "drop" }, icon(glyphs.upload), h("strong", {}, `Drop ${kind} here`), h("span", {}, "or"), choose(multiple ? "Choose files" : "Choose a file", false))
          : h("div", { class: "drop" }, h("strong", {}, files[0]!.name), h("span", {}, formatBytes(files[0]!.size)), choose("Choose another file", true)),
      );
      return;
    }

    const list = h("ul", { class: "files" });
    files.forEach((file, index) => list.appendChild(fileRow(file, index)));
    replace(table, input, list, h("div", { class: "add-more" }, choose(multiple ? "Add files" : "Choose another file", true)));
  };

  const fileRow = (file: File, index: number) => {
    const thumb = h("div", { class: "sheet thumb" });
    const meta = h("span", { class: "meta" }, formatBytes(file.size));
    if (tool.accepts === "pdf") {
      void preview(file, thumb, meta);
    }

    const move = (to: number) => {
      const next = [...files];
      next.splice(to, 0, ...next.splice(index, 1));
      set(next);
    };

    return h(
      "li",
      { class: "file" },
      thumb,
      h("div", {}, h("div", { class: "name" }, file.name), meta),
      h(
        "div",
        { class: "file-actions" },
        multiple && h("button", { class: "icon-button", type: "button", title: "Move up", "aria-label": `Move ${file.name} up`, disabled: index === 0, onclick: () => move(index - 1) }, icon(glyphs.up)),
        multiple && h("button", { class: "icon-button", type: "button", title: "Move down", "aria-label": `Move ${file.name} down`, disabled: index === files.length - 1, onclick: () => move(index + 1) }, icon(glyphs.down)),
        h("button", { class: "icon-button", type: "button", title: "Remove", "aria-label": `Remove ${file.name}`, onclick: () => set(files.filter((_, i) => i !== index)) }, icon(glyphs.close)),
      ),
    );
  };

  input.addEventListener("change", () => {
    set([...files, ...Array.from(input.files ?? [])]);
    input.value = "";
  });
  table.addEventListener("dragover", (e) => {
    e.preventDefault();
    table.classList.add("dragging");
  });
  table.addEventListener("dragleave", (e) => {
    if (!table.contains(e.relatedTarget as Node | null)) {
      table.classList.remove("dragging");
    }
  });
  table.addEventListener("drop", (e) => {
    e.preventDefault();
    table.classList.remove("dragging");
    set([...files, ...Array.from(e.dataTransfer?.files ?? [])]);
  });

  draw();
  return table;
}

async function preview(file: File, thumb: HTMLElement, meta: HTMLElement): Promise<void> {
  try {
    const document = await openPdf(file);
    const { canvas } = await renderPage(document, 1, 64);
    replace(thumb, canvas);
    meta.textContent = `${document.numPages} page${document.numPages === 1 ? "" : "s"}, ${formatBytes(file.size)}`;
    await document.loadingTask.destroy();
  } catch (error) {
    meta.textContent = `${formatBytes(file.size)}. ${previewProblem(error)}`;
  }
}

export interface OptionsForm {
  element: HTMLElement;
  /** The form fields' values, as the API takes them. */
  values(): Record<string, string>;
  files(): Record<string, File[]>;
  /** Fills the options that take a value from the file, from the info tool's answer; null empties them while a file is read. */
  prefill(info: Record<string, unknown> | null): void;
  /** The first required option left empty, if any. */
  missing(): ToolOption | undefined;
}

/** Fields for a tool's options, leaving out those a screen handles itself. */
/** The tool's options as form fields; idPrefix keeps ids apart when a page shows a tool's options twice. */
export function optionsForm(tool: ToolInfo, skip: string[] = [], idPrefix = tool.id): OptionsForm {
  const element = h("div", { class: "options" });
  const readers = new Map<string, () => string | File[] | undefined>();
  const prefills = new Map<string, HTMLInputElement>();
  const fields = new Map<ToolOption, HTMLElement>();

  for (const option of tool.options.filter((o) => !skip.includes(o.name))) {
    const id = `${idPrefix}-${option.name}`;
    const help = option.help ? h("span", { class: "help", id: `${id}-help` }, option.help) : null;
    const described = option.help ? `${id}-help` : undefined;
    let field: HTMLElement;

    switch (option.kind) {
      case "boolean": {
        const box = h("input", { type: "checkbox", id, checked: option.default === "true", "aria-describedby": described });
        readers.set(option.name, () => String(box.checked));
        field = h("div", { class: "field" }, h("label", { class: "check", for: id }, box, h("span", {}, option.label)), help);
        break;
      }
      case "choice": {
        const choices = option.choices ?? [];
        if (option.multiple) {
          // Several may be chosen, such as the languages of a scan: sent as "eng,deu".
          const chosen = new Set((option.default ?? "").split(",").filter(Boolean));
          const group = h("div", { class: "checks" });
          for (const choice of choices) {
            group.appendChild(h("label", { class: "check" }, h("input", { type: "checkbox", value: choice.value, checked: chosen.has(choice.value) }), h("span", {}, choice.label)));
          }

          readers.set(option.name, () => [...group.querySelectorAll<HTMLInputElement>("input:checked")].map((input) => input.value).join(","));
          field = h("fieldset", { class: "field" }, h("legend", {}, option.label), group, help);
        } else if (choices.length <= 3) {
          const group = h("div", { class: "segments" });
          for (const choice of choices) {
            group.appendChild(h("label", {}, h("input", { type: "radio", name: id, value: choice.value, checked: choice.value === (option.default ?? choices[0]?.value), onchange: () => update() }), choice.label));
          }

          readers.set(option.name, () => group.querySelector<HTMLInputElement>("input:checked")?.value);
          field = h("fieldset", { class: "field" }, h("legend", {}, option.label), group, help);
        } else {
          const select = h("select", { id, "aria-describedby": described, onchange: () => update() }, choices.map((c) => h("option", { value: c.value, selected: c.value === option.default }, c.label)));
          readers.set(option.name, () => select.value);
          field = h("div", { class: "field" }, h("label", { for: id }, option.label), select, help);
        }

        break;
      }
      case "color": {
        const input = h("input", { type: "color", id, value: option.default ?? "#000000", "aria-describedby": described });
        readers.set(option.name, () => input.value);
        field = h("div", { class: "field" }, h("label", { for: id }, option.label), input, help);
        break;
      }
      case "file": {
        const input = h("input", { type: "file", id, accept: option.accept, multiple: option.multiple, "aria-describedby": described });
        readers.set(option.name, () => (input.files && input.files.length > 0 ? [...input.files] : undefined));
        field = h("div", { class: "field" }, h("label", { for: id }, option.label), input, help);
        break;
      }
      case "longText":
      case "json": {
        const area = h("textarea", { id, class: option.kind === "json" ? "mono" : "", "aria-describedby": described, spellcheck: option.kind !== "json" });
        if (option.widget === "page-labels") {
          const editor = pageLabelsEditor();
          readers.set(option.name, editor.value);
          field = h("div", { class: "field" }, h("span", { class: "label" }, h("strong", {}, option.label)), editor.element);
          break;
        }

        readers.set(option.name, () => area.value.trim() || undefined);
        field = h("div", { class: "field" }, h("label", { for: id }, option.label), area, help);
        break;
      }
      default: {
        const type = option.kind === "password" ? "password" : option.kind === "number" ? "number" : "text";
        const input = h("input", {
          type,
          id,
          class: option.kind === "pages" ? "mono" : "",
          placeholder: option.kind === "pages" ? option.default ?? "1-3, 5" : "",
          value: option.kind === "number" ? option.default ?? "" : "",
          min: option.kind === "number" ? option.min ?? 1 : undefined,
          max: option.kind === "number" ? option.max : undefined,
          autocomplete: option.kind === "password" ? "new-password" : "off",
          "aria-describedby": described,
        });
        if (option.prefill) {
          // Once the file's value is shown or the field is edited, it is sent even when empty, as "remove
          // this value". Before that an empty field is left out, so a file that couldn't be read loses nothing.
          prefills.set(option.prefill, input);
          input.addEventListener("input", () => {
            input.dataset.known = "edited";
          });
          readers.set(option.name, () => (input.dataset.known ? input.value.trim() : input.value.trim() || undefined));
        } else {
          readers.set(option.name, () => input.value.trim() || undefined);
        }

        // A field with a default is filled in already: only one without may be left empty.
        const optional = !option.required && option.default === undefined && !option.prefill;
        field = h("div", { class: "field" }, h("label", { for: id }, option.label, optional ? h("span", { class: "help" }, " (optional)") : ""), input, help);
      }
    }

    fields.set(option, field);
    element.appendChild(field);
  }

  // Options that apply only to one choice of another, such as "Pages per file" for "Every few pages".
  const update = () => {
    for (const [option, field] of fields) {
      if (option.when) {
        const [other, wanted] = option.when.split("=");
        field.hidden = readers.get(other!)?.() !== wanted;
      }
    }
  };
  update();
  element.classList.add("field-list");
  element.style.display = "grid";
  element.style.gap = "18px";

  const visible = (name: string) => [...fields].some(([o, f]) => o.name === name && !f.hidden);
  return {
    element,
    values: () => {
      const values: Record<string, string> = {};
      for (const [name, read] of readers) {
        const value = read();
        if (typeof value === "string" && visible(name)) {
          values[name] = value;
        }
      }

      return values;
    },
    files: () => {
      const files: Record<string, File[]> = {};
      for (const [name, read] of readers) {
        const value = read();
        if (Array.isArray(value) && visible(name)) {
          files[name] = value;
        }
      }

      return files;
    },
    prefill: (info) => {
      for (const [key, input] of prefills) {
        if (info === null) {
          input.value = "";
          delete input.dataset.known;
          continue;
        }

        if (input.dataset.known === "edited") {
          continue;
        }

        const value = info[key];
        input.dataset.known = "file";
        input.value = typeof value === "string" ? value : "";
      }
    },
    missing: () => [...fields].find(([option, field]) => option.required && !field.hidden && readers.get(option.name)?.() === undefined)?.[0],
  };
}

const labelStyles = [
  ["decimal", "1, 2, 3"],
  ["lowerRoman", "i, ii, iii"],
  ["upperRoman", "I, II, III"],
  ["lowerLetters", "a, b, c"],
  ["upperLetters", "A, B, C"],
  ["none", "No number"],
] as const;

/** Rows of "from page N: style, prefix, first number" for the page labels tool. */
function pageLabelsEditor(): { element: HTMLElement; value: () => string | undefined } {
  const rows = h("div", { class: "rows" });
  const addRow = (page: number, style: string) => {
    const pageInput = h("input", { type: "number", min: 1, value: String(page), "aria-label": "From page" });
    const styleSelect = h("select", { "aria-label": "Numbers" }, labelStyles.map(([value, label]) => h("option", { value, selected: value === style }, label)));
    const prefix = h("input", { type: "text", placeholder: "Prefix, such as A-", "aria-label": "Prefix" });
    const start = h("input", { type: "number", min: 1, value: "1", "aria-label": "First number" });
    const row = h(
      "div",
      { class: "row field" },
      h("label", {}, "From page"),
      pageInput,
      h("label", {}, "Numbers"),
      styleSelect,
      h("label", {}, "Prefix"),
      prefix,
      h("label", {}, "Start at"),
      start,
      h("button", { class: "button quiet wide", type: "button", onclick: () => row.remove() }, "Remove this range"),
    );
    rows.appendChild(row);
  };
  addRow(1, "lowerRoman");
  const element = h("div", { class: "field" }, rows, h("button", { class: "button quiet", type: "button", onclick: () => addRow(2, "decimal") }, "Add a range"));
  const value = () => {
    const ranges = [...rows.querySelectorAll(".row")].map((row) => {
      const [page, style, prefix, start] = row.querySelectorAll<HTMLInputElement | HTMLSelectElement>("input, select");
      return { page: Number(page!.value), style: style!.value, prefix: prefix!.value || undefined, start: Number(start!.value) || 1 };
    });
    return ranges.length ? JSON.stringify(ranges) : undefined;
  };
  return { element, value };
}

/** The run button with its busy state; runs the tool and shows the result or the problem. */
export function runner(label: string, run: () => Promise<ToolOutput>, show: (output: ToolOutput) => Child[], results: HTMLElement): { button: HTMLButtonElement; status: HTMLElement } {
  const status = h("div", { "aria-live": "polite" });
  const button = h("button", { class: "button run", type: "button" }, label);
  button.addEventListener("click", async () => {
    button.disabled = true;
    button.setAttribute("aria-busy", "true");
    replace(status, h("div", { class: "working", role: "progressbar", "aria-label": "Working" }));
    replace(results);
    try {
      const output = await run();
      replace(status);
      replace(results, h("section", { class: "result", "aria-label": "Result" }, ...show(output)));
      results.querySelector<HTMLElement>("h2")?.focus({ preventScroll: false });
    } catch (error) {
      replace(status, problemBox(error));
    } finally {
      button.disabled = false;
      button.removeAttribute("aria-busy");
    }
  });
  return { button, status };
}

/** The heading and download button of a result, and a strip of its first pages for a PDF. */
export function resultHead(output: ToolOutput, title: string, ...details: Child[]): Child[] {
  const strip = output.contentType.startsWith("application/pdf") ? h("div", { class: "strip", "aria-label": "First pages of the result" }) : null;
  const size = h("p", { class: "help" }, formatBytes(output.blob.size));
  if (strip) {
    void (async () => {
      try {
        const document = await openPdf(output.blob);
        size.textContent = `${document.numPages} page${document.numPages === 1 ? "" : "s"}, ${formatBytes(output.blob.size)}${document.numPages > 8 ? ". The first 8 are shown." : ""}`;
        for (let n = 1; n <= Math.min(document.numPages, 8); n++) {
          const { canvas } = await renderPage(document, n, 140);
          strip.appendChild(h("div", { class: "sheet" }, canvas));
        }

        await document.loadingTask.destroy();
      } catch {
        strip.remove();
      }
    })();
  }

  return [
    h(
      "div",
      { class: "result-head" },
      h("div", {}, h("h2", { tabindex: -1 }, title), size),
      h("button", { class: "button", type: "button", onclick: () => download(output.blob, output.fileName) }, `Download ${output.fileName}`),
    ),
    ...details,
    strip,
  ];
}

export { runTool };
