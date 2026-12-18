using System.Text;
using PdfOmnibus.Parsing;
using PdfOmnibus.Security;

namespace PdfOmnibus.Studio.Tools;

/// <summary>Opening and saving documents the same way in every tool.</summary>
internal static class Pdf
{
    public const string ContentType = "application/pdf";

    public static PdfDocument Open(InputFile file, string? password, StudioOptions limits)
    {
        PdfDocument document;
        try
        {
            document = PdfDocument.Open(file.Data, password is null ? null : new PdfOpenOptions { Password = password });
        }
        catch (PdfPasswordException)
        {
            throw new ToolException(password is null
                ? $"{file.Name} needs a password to open. Unlock it first."
                : $"The password doesn't open {file.Name}.");
        }
        catch (PdfParseException error)
        {
            throw new ToolException($"{file.Name} can't be read as a PDF: {error.Message}");
        }
        catch (FormatException error)
        {
            throw new ToolException($"{file.Name} can't be read as a PDF: {error.Message}");
        }

        CheckPages(document, limits, file.Name);
        return document;
    }

    public static void CheckPages(PdfDocument document, StudioOptions limits, string what)
    {
        if (document.Pages.Count > limits.MaxPages)
        {
            throw new ToolException($"{what} has {document.Pages.Count} pages; this server takes at most {limits.MaxPages}.");
        }
    }

    public static byte[] Save(PdfDocument document)
    {
        using var stream = new MemoryStream();
        document.Save(stream);
        return stream.ToArray();
    }

    public static ToolResult Result(string fileName, PdfDocument document, object? report = null) =>
        new(fileName, ContentType, Save(document)) { Report = report };

    /// <summary>The uploaded file's name without its extension, safe to put in a downloaded file's name.</summary>
    public static string BaseName(InputFile file)
    {
        var name = new StringBuilder();
        foreach (char c in Path.GetFileNameWithoutExtension(file.Name))
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ' ')
            {
                name.Append(c);
            }
        }

        string result = name.ToString().Trim(' ', '.');
        return result.Length == 0 ? "document" : result.Length > 80 ? result[..80] : result;
    }

    /// <summary>The name of a tool's output: the input's name and what was done, such as report-redacted.pdf.</summary>
    public static string Named(InputFile file, string suffix, string extension = ".pdf") => $"{BaseName(file)}-{suffix}{extension}";
}
