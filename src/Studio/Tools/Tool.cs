namespace PdfOmnibus.Studio.Tools;

/// <summary>What a tool takes in: PDFs, an HTML file, or a Word, Excel, PowerPoint or OpenDocument file.</summary>
internal enum FileKind
{
    Pdf,
    Html,
    Office,
}

/// <summary>How the web app asks for an option, and how the API reads it from the form.</summary>
internal enum OptionKind
{
    Text,
    LongText,
    Password,
    Number,
    Boolean,
    Choice,
    Pages,
    File,
    Json,
    Color,
}

/// <summary>One value of a <see cref="OptionKind.Choice"/> option.</summary>
internal sealed record Choice(string Value, string Label);

/// <summary>An option of a tool: a form field in the web app, a multipart field in the API.</summary>
internal sealed record ToolOption(string Name, string Label, OptionKind Kind)
{
    public bool Required { get; init; }

    /// <summary>The value when the field is left out, as the form sends it.</summary>
    public string? Default { get; init; }

    public IReadOnlyList<Choice>? Choices { get; init; }

    /// <summary>A sentence under the field.</summary>
    public string? Help { get; init; }

    /// <summary>For <see cref="OptionKind.File"/>: the file types the picker offers, such as ".pfx,.p12".</summary>
    public string? Accept { get; init; }

    /// <summary>For <see cref="OptionKind.Json"/>: the editor the web app shows instead of a text box.</summary>
    public string? Widget { get; init; }

    /// <summary>Shown only while another option has a value, as "mode=every".</summary>
    public string? When { get; init; }

    /// <summary>For <see cref="OptionKind.File"/>: several files may be sent in the field.</summary>
    public bool Multiple { get; init; }

    /// <summary>
    /// The field of the info tool's answer the web app fills this option with when a file is chosen, such as
    /// "title". The option is then always sent, empty too, so that emptying it can mean "remove".
    /// </summary>
    public string? Prefill { get; init; }

    /// <summary>For <see cref="OptionKind.Number"/>: the smallest and largest value the tool takes.</summary>
    public int? Min { get; init; }

    /// <inheritdoc cref="Min"/>
    public int? Max { get; init; }
}

/// <summary>A tool as GET /api/tools lists it.</summary>
internal sealed record ToolInfo(string Id, string Name, string Category, string Description)
{
    public FileKind Accepts { get; init; } = FileKind.Pdf;

    /// <summary>The file types the file picker offers.</summary>
    public string FileTypes => Accepts switch
    {
        FileKind.Html => ".html,.htm,text/html",
        FileKind.Office => OfficeToPdfTool.FileTypes,
        _ => ".pdf,application/pdf",
    };

    public int MinFiles { get; init; } = 1;

    public int MaxFiles { get; init; } = 1;

    /// <summary>What comes back: pdf, zip, json or text.</summary>
    public string Output { get; init; } = "pdf";

    /// <summary>The screen the web app opens the tool in: generic, organize, redact or fill-form.</summary>
    public string Screen { get; init; } = "generic";

    /// <summary>Called by the web app's own screens, not listed on the home page.</summary>
    public bool Hidden { get; init; }

    /// <summary>
    /// Why the tool can't run on this server, such as a program it needs that isn't there; null when it can. The API
    /// answers 501 with this sentence.
    /// </summary>
    public string? Unavailable { get; init; }

    public IReadOnlyList<ToolOption> Options { get; init; } = [];
}

/// <summary>A tool: POST /api/tools/{id} runs it.</summary>
internal interface IPdfTool
{
    ToolInfo Info { get; }

    ToolResult Run(ToolRequest request);
}

/// <summary>An uploaded file, read into memory.</summary>
internal sealed record InputFile(string Name, byte[] Data);

/// <summary>What a tool returns: a file, and perhaps a report the API sends in the X-Tool-Report header.</summary>
internal sealed record ToolResult(string FileName, string ContentType, byte[] Data)
{
    public object? Report { get; init; }
}

/// <summary>A problem with the request or the file that the person can fix: the API answers 400 with the message.</summary>
internal sealed class ToolException(string message) : Exception(message);
