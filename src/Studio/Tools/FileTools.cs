using System.IO.Compression;
using Microsoft.AspNetCore.StaticFiles;

namespace PdfOmnibus.Studio.Tools;

/// <summary>The title, author, subject, keywords and creator a PDF carries: kept when left out, removed when sent empty.</summary>
internal sealed class MetadataTool : IPdfTool
{
    private static readonly string[] Fields = ["title", "author", "subject", "keywords", "creator"];

    public ToolInfo Info { get; } = new("metadata", "Metadata", Categories.Edit, "Change the title, author, subject and keywords a PDF carries.")
    {
        Options =
        [
            new("title", "Title", OptionKind.Text) { Prefill = "title", Help = "Viewers show it in the title bar. The fields start with what the file holds: empty one to remove it." },
            new("author", "Author", OptionKind.Text) { Prefill = "author" },
            new("subject", "Subject", OptionKind.Text) { Prefill = "subject" },
            new("keywords", "Keywords", OptionKind.Text) { Prefill = "keywords", Help = "Separated by commas." },
            new("creator", "Created with", OptionKind.Text) { Prefill = "creator", Help = "The application the document was made in." },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        DocumentInfo info = document.Info;
        var changed = new List<string>();
        foreach (string field in Fields)
        {
            if (request.Raw(field) is not { } sent)
            {
                continue;
            }

            string? value = sent.Trim().Length == 0 ? null : sent.Trim();
            if (value is { Length: > 2000 })
            {
                throw new ToolException($"\"{field}\" is too long: at most 2000 characters.");
            }

            string? before = field switch { "title" => info.Title, "author" => info.Author, "subject" => info.Subject, "keywords" => info.Keywords, _ => info.Creator };
            if (before == value)
            {
                continue;
            }

            switch (field)
            {
                case "title": info.Title = value; break;
                case "author": info.Author = value; break;
                case "subject": info.Subject = value; break;
                case "keywords": info.Keywords = value; break;
                default: info.Creator = value; break;
            }

            changed.Add(field);
        }

        if (changed.Count > 0)
        {
            info.ModificationDate = DateTimeOffset.UtcNow;
        }

        return Pdf.Result(Pdf.Named(request.File, "metadata"), document, new { changed });
    }
}

/// <summary>Files attached to a PDF, as viewers list them in their attachments panel.</summary>
internal sealed class AttachTool : IPdfTool
{
    private static readonly FileExtensionContentTypeProvider Types = new();

    public ToolInfo Info { get; } = new("attach", "Attach files", Categories.Edit, "Attach files, such as a spreadsheet or the source document, to a PDF.")
    {
        Options =
        [
            new("attachments", "Files to attach", OptionKind.File) { Required = true, Multiple = true, Help = "A file with the name of one attached already replaces it." },
            new("description", "Description", OptionKind.Text) { Help = "Shown with each file in the attachments panel." },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        IReadOnlyList<InputFile> files = request.OptionFiles("attachments");
        if (files.Count == 0)
        {
            throw new ToolException("Choose at least one file to attach, in \"attachments\".");
        }

        string? description = request.Text("description")?.Trim();
        int replaced = 0;
        foreach (InputFile file in files)
        {
            if (document.Attachments.Remove(file.Name))
            {
                replaced++;
            }

            string type = Types.TryGetContentType(file.Name, out string? found) ? found : "application/octet-stream";
            document.Attachments.Add(file.Name, file.Data, type, description);
        }

        return Pdf.Result(Pdf.Named(request.File, "attached"), document, new { attached = files.Count, replaced, attachments = document.Attachments.Count });
    }
}

/// <summary>The files attached to a PDF, in one ZIP file, with names that can't reach outside the folder they unpack to.</summary>
internal sealed class ExtractAttachmentsTool : IPdfTool
{
    public ToolInfo Info { get; } = new("extract-attachments", "Get attached files", Categories.Edit, "Save the files attached to a PDF, all in one ZIP file.")
    {
        Output = "zip",
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        if (document.Attachments.Count == 0)
        {
            throw new ToolException($"{request.File.Name} has no attached files.");
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>();
        var elsewhere = new List<string>();
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (PdfAttachment attachment in document.Attachments)
            {
                byte[] data;
                try
                {
                    data = attachment.GetData();
                }
                catch (InvalidOperationException)
                {
                    elsewhere.Add(attachment.FileName); // Only a reference to a file outside the PDF.
                    continue;
                }

                string name = Unique(SafeName(attachment.FileName, names.Count + 1), used);
                names.Add(name);
                using Stream entry = archive.CreateEntry(name, CompressionLevel.Fastest).Open();
                entry.Write(data);
            }
        }

        if (names.Count == 0)
        {
            throw new ToolException($"{request.File.Name} only refers to files kept outside it, so there is nothing to save.");
        }

        var warnings = elsewhere.Select(name => $"\"{name}\" is kept outside the PDF, which only refers to it.").ToList();
        return new ToolResult(Pdf.Named(request.File, "attachments", ".zip"), "application/zip", zip.ToArray()) { Report = new { files = names, warnings } };
    }

    /// <summary>The last part of a name, with no folders, drive letters or characters file systems refuse.</summary>
    public static string SafeName(string name, int number)
    {
        string last = name.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        var safe = new string([.. last.Select(c => c < 32 || "<>:\"|?*".Contains(c) ? '_' : c)]).Trim(' ', '.');
        return safe.Length == 0 ? $"attachment-{number}" : safe.Length > 120 ? safe[..120] : safe;
    }

    private static string Unique(string name, HashSet<string> used)
    {
        string result = name;
        for (int n = 2; !used.Add(result); n++)
        {
            result = $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
        }

        return result;
    }
}
