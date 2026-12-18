import { ProblemError, runTool, type ToolInfo, type ToolOutput } from "../api";
import { h, icon, replace, type Child } from "../dom";
import { glyphs, toolIcon } from "../icons";
import { dropArea, optionsForm, resultHead, runner, toolPage, type OptionsForm } from "../ui";
import { plural } from "../words";
import { details, showResult } from "./tool";

const MaxSteps = 10;

/** What a tool gives when it isn't a PDF, for "… so it has to be the last step". */
const outputs: Record<ToolInfo["output"], string> = { pdf: "a PDF", zip: "a ZIP file", json: "a report", text: "text" };

interface Step {
  key: number;
  tool: ToolInfo;
  form: OptionsForm;
}

/**
 * Several tools in a row: the files go to the first step, each step works on what the one before made, and the last
 * step's result comes back. Tools with screens of their own (organize, redact, fill in a form) need the file in front
 * of them, so they aren't offered here.
 */
export function pipelineScreen(root: HTMLElement, pipeline: ToolInfo, tools: ToolInfo[]): void {
  const usable = tools.filter((t) => !t.hidden && !t.unavailable && t.screen === "generic" && t.accepts === "pdf");
  let files: File[] = [];
  let steps: Step[] = [];
  let next = 1;

  const list = h("ol", { class: "steps", "aria-label": "Steps" });
  const results = h("div");
  const hint = h("p", { class: "help" });
  const summary = h("p", { class: "flow" });

  const { button, status } = runner("Run the steps", () => {
    for (const [index, step] of steps.entries()) {
      const missing = step.form.missing();
      if (missing) {
        return Promise.reject(new ProblemError(`Step ${index + 1} (${step.tool.name}): fill in "${missing.label}" first.`, 0));
      }
    }

    const optionFiles: Record<string, File[]> = {};
    for (const [index, step] of steps.entries()) {
      for (const [name, chosen] of Object.entries(step.form.files())) {
        optionFiles[`step${index + 1}.${name}`] = chosen;
      }
    }

    const body = steps.map((step) => ({ tool: step.tool.id, options: step.form.values() }));
    return runTool(pipeline.id, files, { steps: JSON.stringify(body) }, optionFiles);
  }, (output) => showPipelineResult(tools, output), results);

  /** Why the steps can't run as they are, or null when they can. */
  const problem = (): string | null => {
    const first = steps[0];
    if (files.length === 0) {
      return "Add a file first.";
    }

    if (!first) {
      return "Add a step first.";
    }

    if (files.length < first.tool.minFiles) {
      return `${first.tool.name} takes at least ${first.tool.minFiles} files.`;
    }

    if (files.length > first.tool.maxFiles) {
      return `${first.tool.name} takes one file. Start with Merge to combine several.`;
    }

    for (const [index, step] of steps.entries()) {
      if (index > 0 && step.tool.minFiles > 1) {
        return `${step.tool.name} takes several files, so it has to be the first step.`;
      }

      if (index < steps.length - 1 && step.tool.output !== "pdf") {
        return `${step.tool.name} gives ${outputs[step.tool.output]}, so it has to be the last step.`;
      }
    }

    return null;
  };

  const sync = () => {
    const why = problem();
    button.disabled = why !== null;
    button.textContent = steps.length > 1 ? `Run ${steps.length} steps` : "Run the step";
    hint.textContent = why ?? "";
    summary.textContent = steps.length > 0 ? steps.map((s) => s.tool.name).join(" → ") : "";
    add.disabled = steps.length >= MaxSteps;
    picker.disabled = steps.length >= MaxSteps;
  };

  const move = (step: Step, by: number) => {
    const from = steps.indexOf(step);
    const to = from + by;
    if (to < 0 || to >= steps.length) {
      return;
    }

    steps = steps.toSpliced(from, 1).toSpliced(to, 0, step);
    draw();
    list.querySelector<HTMLElement>(`[data-key="${step.key}"] h3`)?.focus();
  };

  const remove = (step: Step) => {
    steps = steps.filter((s) => s !== step);
    draw();
    picker.focus();
  };

  const draw = () => {
    if (steps.length === 0) {
      replace(list, h("li", { class: "step empty-step" }, "No steps yet. Choose a tool below to add the first one."));
    } else {
      replace(
        list,
        steps.map((step, index) =>
          h(
            "li",
            { class: "step", "data-key": String(step.key) },
            h(
              "div",
              { class: "step-head" },
              h("span", { class: "step-number", "aria-hidden": "true" }, String(index + 1)),
              icon(toolIcon(step.tool.id)),
              h("h3", { tabindex: -1 }, h("span", { class: "visually-hidden" }, `Step ${index + 1}: `), step.tool.name),
              h("button", { class: "icon-button", type: "button", title: "Move up", "aria-label": `Move ${step.tool.name} up`, disabled: index === 0, onclick: () => move(step, -1) }, icon(glyphs.up)),
              h("button", { class: "icon-button", type: "button", title: "Move down", "aria-label": `Move ${step.tool.name} down`, disabled: index === steps.length - 1, onclick: () => move(step, 1) }, icon(glyphs.down)),
              h("button", { class: "icon-button", type: "button", title: "Remove", "aria-label": `Remove ${step.tool.name}`, onclick: () => remove(step) }, icon(glyphs.close)),
            ),
            step.tool.options.length > 0 ? step.form.element : h("p", { class: "help" }, "Nothing to set."),
          ),
        ),
      );
    }

    sync();
  };

  const picker = h(
    "select",
    { id: "add-step", "aria-describedby": "add-step-help" },
    h("option", { value: "" }, "Choose a tool…"),
    [...new Set(usable.map((t) => t.category))].map((category) =>
      h("optgroup", { label: category }, usable.filter((t) => t.category === category).map((t) => h("option", { value: t.id }, t.name))),
    ),
  );
  const add = h("button", { class: "button quiet", type: "button" }, "Add step");
  add.addEventListener("click", () => {
    const tool = usable.find((t) => t.id === picker.value);
    if (!tool) {
      picker.focus();
      return;
    }

    const key = next++;
    steps = [...steps, { key, tool, form: optionsForm(tool, [], `step${key}-${tool.id}`) }];
    picker.value = "";
    draw();
    list.querySelector<HTMLElement>(`[data-key="${key}"] h3`)?.focus();
  });

  toolPage(
    root,
    pipeline,
    h(
      "div",
      { class: "workspace" },
      h(
        "div",
        { class: "pipeline" },
        dropArea(pipeline, (chosen) => {
          files = chosen;
          sync();
        }),
        list,
        h(
          "div",
          { class: "field add-step" },
          h("label", { for: "add-step" }, "Add a step"),
          h("div", { class: "add-row" }, picker, add),
          h("span", { class: "help", id: "add-step-help" }, `Up to ${MaxSteps} steps. Each works on what the step before made.`),
        ),
      ),
      h("aside", { class: "panel", "aria-label": "Run" }, summary, button, hint, status),
    ),
    results,
  );
  draw();
}

/** The last step's result, with a line for what each step did. */
function showPipelineResult(tools: ToolInfo[], output: ToolOutput): Child[] {
  const steps = Array.isArray(output.report?.steps) ? (output.report.steps as { tool: string; name: string; report?: Record<string, unknown> }[]) : [];
  const done = h(
    "ol",
    { class: "step-results" },
    steps.map((step) => h("li", {}, h("strong", {}, step.name), ...details(step.tool, step.report ?? {}))),
  );

  const last = tools.find((t) => t.id === steps.at(-1)?.tool);
  if (last && last.output !== "pdf" && last.output !== "zip") {
    // Reports and text show as the tool shows them on its own.
    return [...showResult(last, { ...output, report: steps.at(-1)?.report ?? null }), done];
  }

  return resultHead(output, `${plural(steps.length, "step")} done`, done);
}
