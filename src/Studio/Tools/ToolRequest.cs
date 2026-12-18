using System.Globalization;
using System.Text.Json;

namespace PdfOmnibus.Studio.Tools;

/// <summary>A tool's input: the uploaded files and the form fields, with readers that turn bad values into
/// <see cref="ToolException"/>s.</summary>
internal sealed class ToolRequest(
    IReadOnlyList<InputFile> files,
    IReadOnlyDictionary<string, string> values,
    IReadOnlyDictionary<string, List<InputFile>> optionFiles,
    StudioOptions limits,
    CancellationToken cancellation = default)
{
    public IReadOnlyList<InputFile> Files => files;

    public StudioOptions Limits => limits;

    /// <summary>Cancelled when the caller goes away: outside programs a tool runs are stopped then.</summary>
    public CancellationToken Cancellation => cancellation;

    /// <summary>The one file of a tool that takes one.</summary>
    public InputFile File => files.Count == 1 ? files[0] : throw new ToolException("Send exactly one file.");

    /// <summary>A text field, or null when it is missing or empty.</summary>
    public string? Text(string name) => values.TryGetValue(name, out string? value) && value.Length > 0 ? value : null;

    public string RequiredText(string name) => Text(name) ?? throw new ToolException($"\"{name}\" is required.");

    public bool Flag(string name, bool fallback = false) => Text(name)?.Trim().ToLowerInvariant() switch
    {
        null => fallback,
        "true" or "on" or "1" or "yes" => true,
        "false" or "off" or "0" or "no" => false,
        string other => throw new ToolException($"\"{name}\" must be true or false, not \"{other}\"."),
    };

    public int Number(string name, int fallback, int min, int max)
    {
        string? text = Text(name);
        if (text is null)
        {
            return fallback;
        }

        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
        {
            throw new ToolException($"\"{name}\" must be a whole number from {min} to {max}.");
        }

        return value;
    }

    /// <summary>A color as #RRGGBB, as a color picker sends it.</summary>
    public Content.Color Color(string name, string fallback)
    {
        string text = Text(name)?.Trim() ?? fallback;
        if (text.Length != 7 || text[0] != '#' || !text[1..].All(char.IsAsciiHexDigit))
        {
            throw new ToolException($"\"{name}\" must be a color as #RRGGBB, such as #808080, not \"{text}\".");
        }

        return Content.Color.FromHex(text);
    }

    /// <summary>A JSON field, read with the API's JSON settings (camelCase names).</summary>
    public T Json<T>(string name)
    {
        string text = RequiredText(name);
        try
        {
            return JsonSerializer.Deserialize<T>(text, Api.Json) ?? throw new ToolException($"\"{name}\" is empty.");
        }
        catch (JsonException error)
        {
            throw new ToolException($"\"{name}\" isn't valid JSON: {error.Message}");
        }
    }

    /// <summary>A file sent in a field of its own, such as the certificate to sign with: the first, if several came.</summary>
    public InputFile? OptionFile(string name) => optionFiles.TryGetValue(name, out List<InputFile>? files) ? files[0] : null;

    /// <summary>The names of the fields files came in, other than "files".</summary>
    public IEnumerable<string> OptionFileFields => optionFiles.Keys;

    /// <summary>Every file sent in a field, in the order they came.</summary>
    public IReadOnlyList<InputFile> OptionFiles(string name) => optionFiles.TryGetValue(name, out List<InputFile>? files) ? files : [];

    /// <summary>A field as it was sent, even empty, or null when it wasn't: to tell "leave it" from "remove it".</summary>
    public string? Raw(string name) => values.TryGetValue(name, out string? value) ? value : null;

    public PdfDocument Open(InputFile file, string? password = null) => Pdf.Open(file, password, limits);
}
