import { ProblemError, runTool, type ToolInfo } from "../api";
import { h, replace } from "../dom";
import { dropArea, notice, optionsForm, problemBox, resultHead, runner, toolPage } from "../ui";
import { doneLabel } from "../words";

interface Field {
  name: string;
  type: "text" | "checkbox" | "radio" | "choice" | "multiselect" | "signature" | "button";
  value?: string | null;
  values?: string[];
  multiline?: boolean;
  maxLength?: number;
  editable?: boolean;
  readOnly: boolean;
  required: boolean;
  options?: { value: string; text: string }[];
}

/** A form's fields as inputs, read from the file; the values go back by field name. */
export function fillFormScreen(root: HTMLElement, tool: ToolInfo): void {
  let file: File | null = null;
  let readers: [string, () => unknown][] = [];
  const form = optionsForm(tool, ["values"]);
  const fieldsArea = h("section", { class: "panel", "aria-label": "Form fields", hidden: true });
  const results = h("div");

  const { button, status } = runner(
    "Fill in form",
    () => {
      if (!file) {
        return Promise.reject(new ProblemError("Add a file first.", 0));
      }

      const values = Object.fromEntries(readers.map(([name, read]) => [name, read()]));
      return runTool(tool.id, [file], { ...form.values(), values: JSON.stringify(values) });
    },
    (output) => {
      const viewerDraws = (output.report?.viewerDraws as string[] | undefined) ?? [];
      return resultHead(
        output,
        doneLabel(tool.id),
        viewerDraws.length > 0 &&
          notice("plain", `The form's font can't show some of the text in ${viewerDraws.map((n) => `"${n}"`).join(", ")}. PDF viewers show it in a font of their own, so it may look different from the rest of the form.`),
      );
    },
    results,
  );
  button.disabled = true;

  const load = async (chosen: File | undefined) => {
    file = chosen ?? null;
    readers = [];
    replace(results);
    button.disabled = true;
    if (!file) {
      fieldsArea.hidden = true;
      return;
    }

    fieldsArea.hidden = false;
    replace(fieldsArea, h("p", { class: "help" }, "Reading the form…"));
    try {
      const output = await runTool("form-fields", [file], {});
      const fields = (JSON.parse(await output.blob.text()) as { fields: Field[] }).fields;
      const editable = fields.filter((f) => !f.readOnly && f.type !== "signature" && f.type !== "button");
      if (editable.length === 0) {
        replace(fieldsArea, notice("plain", fields.length ? "This form has no fields that can be filled in." : "This PDF has no form fields."));
        return;
      }

      replace(fieldsArea, h("h2", {}, `Fields of ${file.name}`), ...editable.map(input));
      button.disabled = false;
    } catch (error) {
      replace(fieldsArea, problemBox(error));
    }
  };

  const input = (field: Field) => {
    const id = `field-${readers.length}`;
    const label = h("label", { for: id }, field.name, field.required ? " (required)" : "");
    switch (field.type) {
      case "checkbox": {
        const box = h("input", { type: "checkbox", id, checked: field.value === "true" });
        readers.push([field.name, () => box.checked]);
        return h("div", { class: "field" }, h("label", { class: "check", for: id }, box, h("span", {}, field.name)));
      }
      case "radio": {
        const group = h("div", { class: "segments", role: "radiogroup", "aria-label": field.name });
        for (const option of field.options ?? []) {
          group.appendChild(h("label", {}, h("input", { type: "radio", name: id, value: option.value, checked: option.value === field.value }), option.text));
        }

        readers.push([field.name, () => group.querySelector<HTMLInputElement>("input:checked")?.value ?? null]);
        return h("fieldset", { class: "field" }, h("legend", {}, field.name), group);
      }
      case "multiselect": {
        const select = h("select", { id, multiple: true }, (field.options ?? []).map((o) => h("option", { value: o.value, selected: field.values?.includes(o.value) }, o.text)));
        readers.push([field.name, () => [...select.selectedOptions].map((o) => o.value)]);
        return h("div", { class: "field" }, label, select);
      }
      case "choice": {
        if (field.editable) {
          const listId = `${id}-list`;
          const box = h("input", { type: "text", id, list: listId, value: field.value ?? "" });
          readers.push([field.name, () => box.value]);
          return h("div", { class: "field" }, label, box, h("datalist", { id: listId }, (field.options ?? []).map((o) => h("option", { value: o.value }, o.text))));
        }

        const select = h("select", { id }, h("option", { value: "" }, "None"), (field.options ?? []).map((o) => h("option", { value: o.value, selected: o.value === field.value }, o.text)));
        readers.push([field.name, () => select.value || null]);
        return h("div", { class: "field" }, label, select);
      }
      default: {
        const box = field.multiline
          ? h("textarea", { id, maxLength: field.maxLength ?? undefined }, field.value ?? "")
          : h("input", { type: "text", id, value: field.value ?? "", maxLength: field.maxLength ?? undefined });
        readers.push([field.name, () => box.value]);
        return h("div", { class: "field" }, label, box);
      }
    }
  };

  toolPage(
    root,
    tool,
    h(
      "div",
      { class: "workspace" },
      h("div", { style: "display: grid; gap: 28px" }, dropArea(tool, (files) => void load(files[0])), fieldsArea),
      h("aside", { class: "panel", "aria-label": "Options" }, form.element, button, status),
    ),
    results,
  );
}
