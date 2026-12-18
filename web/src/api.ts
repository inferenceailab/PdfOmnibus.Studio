// The server's REST API: GET /api/tools and POST /api/tools/{id}.

export type OptionKind = "text" | "longText" | "password" | "number" | "boolean" | "choice" | "pages" | "file" | "json" | "color";

export interface ToolOption {
  name: string;
  label: string;
  kind: OptionKind;
  required: boolean;
  default?: string;
  choices?: { value: string; label: string }[];
  help?: string;
  accept?: string;
  widget?: string;
  when?: string;
  min?: number;
  max?: number;
  multiple?: boolean;
  prefill?: string;
}

export interface ToolInfo {
  id: string;
  name: string;
  category: string;
  description: string;
  accepts: "pdf" | "html" | "office";
  /** What the file picker offers, such as ".pdf,application/pdf". */
  fileTypes: string;
  minFiles: number;
  maxFiles: number;
  output: "pdf" | "zip" | "json" | "text";
  screen: "generic" | "organize" | "redact" | "fill-form" | "pipeline";
  hidden: boolean;
  /** Why the tool can't run on this server, such as a program it needs that isn't there. */
  unavailable?: string;
  options: ToolOption[];
}

export interface ToolOutput {
  blob: Blob;
  fileName: string;
  contentType: string;
  report: Record<string, unknown> | null;
}

/** What the server said went wrong, in a sentence meant for people. */
export class ProblemError extends Error {
  constructor(message: string, readonly status: number) {
    super(message);
  }
}

let tools: Promise<ToolInfo[]> | null = null;

export function listTools(): Promise<ToolInfo[]> {
  tools ??= fetch("/api/tools").then(async (response) => {
    if (!response.ok) {
      throw new ProblemError(`The server didn't list its tools (${response.status}).`, response.status);
    }

    return (await response.json()) as ToolInfo[];
  });
  return tools;
}

export async function runTool(id: string, files: File[], values: Record<string, string>, optionFiles: Record<string, File[]> = {}): Promise<ToolOutput> {
  const form = new FormData();
  for (const file of files) {
    form.append("files", file, file.name);
  }

  for (const [name, value] of Object.entries(values)) {
    form.append(name, value);
  }

  for (const [name, chosen] of Object.entries(optionFiles)) {
    for (const file of chosen) {
      form.append(name, file, file.name);
    }
  }

  let response: Response;
  try {
    response = await fetch(`/api/tools/${encodeURIComponent(id)}`, { method: "POST", body: form });
  } catch {
    throw new ProblemError("The server can't be reached. Check that it's running, then try again.", 0);
  }

  if (!response.ok) {
    throw new ProblemError(await problem(response), response.status);
  }

  const header = response.headers.get("X-Tool-Report");
  return {
    blob: await response.blob(),
    fileName: fileName(response.headers.get("Content-Disposition")) ?? "result",
    contentType: response.headers.get("Content-Type") ?? "application/octet-stream",
    report: header ? (JSON.parse(decodeBase64(header)) as Record<string, unknown>) : null,
  };
}

async function problem(response: Response): Promise<string> {
  if (response.status === 503) {
    return "The server is busy with other files. Try again in a minute.";
  }

  try {
    const body = (await response.json()) as { detail?: string; title?: string };
    return body.detail ?? body.title ?? `The server answered ${response.status}.`;
  } catch {
    return response.status === 413 ? "The files are larger than this server takes." : `The server answered ${response.status}.`;
  }
}

function fileName(disposition: string | null): string | null {
  if (!disposition) {
    return null;
  }

  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(disposition);
  if (encoded?.[1]) {
    return decodeURIComponent(encoded[1]);
  }

  return /filename="?([^";]+)"?/i.exec(disposition)?.[1] ?? null;
}

function decodeBase64(text: string): string {
  const binary = atob(text);
  return new TextDecoder().decode(Uint8Array.from(binary, (c) => c.charCodeAt(0)));
}
