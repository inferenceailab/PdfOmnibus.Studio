using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace PdfOmnibus.Studio.Tools;

/// <summary>One step of a pipeline: a tool and its options, as the tool's own fields would carry them.</summary>
internal sealed record PipelineStep(string Tool, Dictionary<string, JsonElement>? Options);

/// <summary>
/// Several tools in a row, each working on what the one before made, in one request: the files go to the first step,
/// and the last step's result comes back. A file an option takes, such as a stamp's image, is sent as
/// "step{n}.{option}", n counting from 1. Every step is checked before the first runs, so a pipeline that can't
/// finish does no work.
/// </summary>
internal sealed class PipelineTool(Func<string, IPdfTool?> find) : IPdfTool
{
    public const int MaxSteps = 10;

    public ToolInfo Info { get; } = new("pipeline", "Several tools in a row", Categories.Automate, "Run tools one after another on the same file, such as crop, then number the pages, then add a password.")
    {
        MinFiles = 1,
        MaxFiles = 50, // as many as merge takes
        Screen = "pipeline",
        Options =
        [
            new("steps", "Steps", OptionKind.Json)
            {
                Required = true,
                Help = "A list of {\"tool\": \"stamp\", \"options\": {\"text\": \"APPROVED\"}}, run in order. GET /api/tools lists the tools and their options.",
            },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        List<PipelineStep> steps = request.Json<List<PipelineStep>>("steps");
        IPdfTool[] tools = Check(steps, request.Files.Count);

        IReadOnlyList<InputFile> files = request.Files;
        var reports = new List<object>();
        ToolResult? result = null;
        for (int i = 0; i < steps.Count; i++)
        {
            ToolInfo info = tools[i].Info;
            string step = $"Step {i + 1} ({info.Name})";
            var stepRequest = new ToolRequest(files, Values(steps[i], step), OptionFiles(request, i + 1), request.Limits, request.Cancellation);
            try
            {
                result = tools[i].Run(stepRequest);
            }
            catch (ToolException error)
            {
                throw new ToolException($"{step}: {error.Message}");
            }
            catch (CryptographicException error)
            {
                throw new ToolException($"{step}: a cryptographic step failed: {error.Message}");
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                throw new PipelineStepException(step, error);
            }

            reports.Add(new { tool = info.Id, name = info.Name, report = result.Report });

            // The next step sees the file under the name it came in with, so its result is named after it too.
            string name = files.Count == 1 ? files[0].Name : result.FileName;
            files = [new InputFile(name, result.Data)];
        }

        return result! with { Report = new { steps = reports } };
    }

    private IPdfTool[] Check(List<PipelineStep> steps, int fileCount)
    {
        if (steps.Count == 0)
        {
            throw new ToolException("Add at least one step.");
        }

        if (steps.Count > MaxSteps)
        {
            throw new ToolException($"A pipeline has at most {MaxSteps} steps; this one has {steps.Count}.");
        }

        var tools = new IPdfTool[steps.Count];
        for (int i = 0; i < steps.Count; i++)
        {
            string id = steps[i].Tool ?? "";
            if (id == Info.Id || find(id) is not { } tool)
            {
                throw new ToolException($"Step {i + 1}: there is no tool \"{id}\". GET /api/tools lists them.");
            }

            ToolInfo info = tool.Info;
            string step = $"Step {i + 1} ({info.Name})";
            if (info.Unavailable is { } why)
            {
                throw new ToolException($"{step}: {why}");
            }

            if (i == 0 && (fileCount < info.MinFiles || fileCount > info.MaxFiles))
            {
                string wanted = info.MinFiles == info.MaxFiles ? $"{info.MinFiles}" : $"{info.MinFiles} to {info.MaxFiles}";
                throw new ToolException($"{step} takes {wanted} file{(info.MaxFiles == 1 ? "" : "s")}; {fileCount} came.");
            }

            if (i > 0 && info.MinFiles > 1)
            {
                throw new ToolException($"{step} takes several files, so it can only be the first step.");
            }

            if (i > 0 && info.Accepts != FileKind.Pdf)
            {
                throw new ToolException($"{step} takes {(info.Accepts == FileKind.Html ? "an HTML file" : "an Office file")}, so it can only be the first step.");
            }

            if (i < steps.Count - 1 && info.Output != "pdf")
            {
                throw new ToolException($"{step} gives {Output(info.Output)}, not a PDF, so it can only be the last step.");
            }

            tools[i] = tool;
        }

        return tools;
    }

    private static string Output(string kind) => kind switch
    {
        "zip" => "a ZIP file",
        "json" => "a report",
        "text" => "text",
        _ => kind,
    };

    /// <summary>The step's options as form fields: text as it is, numbers and true/false as written, lists and objects as JSON.</summary>
    private static Dictionary<string, string> Values(PipelineStep step, string name)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string key, JsonElement value) in step.Options ?? [])
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                    values[key] = value.GetString()!;
                    break;
                case JsonValueKind.Number:
                    values[key] = value.GetRawText();
                    break;
                case JsonValueKind.True or JsonValueKind.False:
                    values[key] = value.GetBoolean() ? "true" : "false";
                    break;
                case JsonValueKind.Null:
                    break;
                case JsonValueKind.Array or JsonValueKind.Object:
                    values[key] = value.GetRawText();
                    break;
                default:
                    throw new ToolException($"{name}: \"{key}\" has a value Studio can't read.");
            }
        }

        return values;
    }

    /// <summary>The files sent for one step, as "step{n}.{option}", under their option's own name.</summary>
    private static Dictionary<string, List<InputFile>> OptionFiles(ToolRequest request, int number)
    {
        string prefix = string.Create(CultureInfo.InvariantCulture, $"step{number}.");
        var files = new Dictionary<string, List<InputFile>>(StringComparer.Ordinal);
        foreach (string field in request.OptionFileFields.Where(f => f.StartsWith(prefix, StringComparison.Ordinal)))
        {
            files[field[prefix.Length..]] = [.. request.OptionFiles(field)];
        }

        return files;
    }
}

/// <summary>A step that failed in a way the tool didn't foresee; the API names the step and logs the cause.</summary>
internal sealed class PipelineStepException(string step, Exception cause) : Exception($"{step} failed.", cause)
{
    public string Step { get; } = step;
}
