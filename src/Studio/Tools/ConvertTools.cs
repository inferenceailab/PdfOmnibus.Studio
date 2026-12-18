using System.Text;
using PdfOmnibus.Html;

namespace PdfOmnibus.Studio.Tools;

/// <summary>HTML and CSS written for paper to PDF. The HTML may only use what it carries itself: see <see cref="HtmlGuard"/>.</summary>
internal sealed class HtmlToPdfTool : IPdfTool
{
    private static readonly Dictionary<string, (double Width, double Height)> PageSizes = new(StringComparer.Ordinal)
    {
        ["a4"] = (595.276, 841.890),
        ["a3"] = (841.890, 1190.551),
        ["a5"] = (419.528, 595.276),
        ["letter"] = (612, 792),
        ["legal"] = (612, 1008),
    };

    public ToolInfo Info { get; } = new("html-to-pdf", "HTML to PDF", Categories.Convert, "Turn an HTML page written for paper, such as an invoice or a letter, into a PDF.")
    {
        Accepts = FileKind.Html,
        Options =
        [
            new("pageSize", "Page size", OptionKind.Choice)
            {
                Default = "auto",
                Choices = [new("auto", "As the page's CSS says (else A4)"), new("a4", "A4"), new("letter", "Letter"), new("legal", "Legal"), new("a3", "A3"), new("a5", "A5")],
            },
            new("landscape", "Landscape", OptionKind.Boolean) { Default = "false" },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        HtmlDocument document = HtmlDocument.Parse(Texts.Utf8(request.File.Data));
        HtmlGuard.Check(document);

        (double Width, double Height)? size = request.Text("pageSize") switch
        {
            null or "auto" => null,
            string name when PageSizes.TryGetValue(name, out var found) => found,
            string other => throw new ToolException($"\"{other}\" isn't a page size this tool knows."),
        };
        if (size is { } s && request.Flag("landscape"))
        {
            size = (s.Height, s.Width);
        }

        var warnings = new List<string>();
        var options = new HtmlRenderOptions
        {
            // Relative URLs resolve to a web address the renderer won't load, never to a file on the server.
            BaseUri = new Uri("https://localhost/"),
            LoadStyleSheet = _ => null,
            PageSize = size,
            Warning = warning =>
            {
                if (warnings.Count < 20)
                {
                    warnings.Add(warning);
                }
            },
        };

        using var output = new MemoryStream();
        try
        {
            HtmlRenderer.Render(document, output, options);
        }
        catch (HtmlException error)
        {
            throw new ToolException(error.Message);
        }

        return new ToolResult(Pdf.Named(request.File, "html"), Pdf.ContentType, output.ToArray()) { Report = new { warnings } };
    }
}

/// <summary>The text of every page, in reading order; pages end with a form feed, as pdftotext writes them.</summary>
internal sealed class PdfToTextTool : IPdfTool
{
    public ToolInfo Info { get; } = new("pdf-to-text", "PDF to text", Categories.Convert, "Get the text of a PDF, in reading order.")
    {
        Output = "text",
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        var text = new StringBuilder();
        foreach (PdfPage page in document.Pages)
        {
            text.Append(page.ExtractText()).Append('\f');
        }

        return new ToolResult(Pdf.Named(request.File, "text", ".txt"), "text/plain; charset=utf-8", new UTF8Encoding(false).GetBytes(text.ToString()));
    }
}

/// <summary>What a file holds: pages and their sizes, metadata, encryption, form, signatures, attachments.</summary>
internal sealed class InfoTool : IPdfTool
{
    public ToolInfo Info { get; } = new("info", "PDF info", Categories.Convert, "See a PDF's pages, sizes, metadata, form fields, signatures and attached files.")
    {
        Output = "json",
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        DocumentInfo info = document.Info;
        var result = new
        {
            pageCount = document.Pages.Count,
            pages = document.Pages.Take(500).Select((page, i) => new
            {
                number = i + 1,
                label = document.GetPageLabel(i),
                width = Math.Round(page.Width, 2),
                height = Math.Round(page.Height, 2),
                rotation = page.Rotation,
            }),
            title = info.Title,
            author = info.Author,
            subject = info.Subject,
            keywords = info.Keywords,
            creator = info.Creator,
            producer = info.Producer,
            created = info.CreationDate,
            modified = info.ModificationDate,
            encrypted = document.IsEncrypted,
            formFields = document.Form.Fields.Count,
            signatures = document.Form.Fields.OfType<Forms.PdfSignatureField>().Count(f => f.IsSigned),
            attachments = document.Attachments.Select(a => new { a.Name, a.MimeType, size = a.GetData().Length }),
            invoice = document.Invoice?.Profile.ToString(),
        };

        return Api.JsonResult(Pdf.Named(request.File, "info", ".json"), result);
    }
}
