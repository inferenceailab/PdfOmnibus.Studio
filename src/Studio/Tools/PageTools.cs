using System.IO.Compression;

namespace PdfOmnibus.Studio.Tools;

internal static class Categories
{
    public const string Pages = "Pages";
    public const string Security = "Security";
    public const string Forms = "Forms";
    public const string Edit = "Edit";
    public const string Layout = "Layout";
    public const string Automate = "Automate";
    public const string Convert = "Convert";
}

/// <summary>Several PDFs into one, in the order they were sent.</summary>
internal sealed class MergeTool : IPdfTool
{
    public ToolInfo Info { get; } = new("merge", "Merge", Categories.Pages, "Combine several PDFs into one, in the order you list them.")
    {
        MinFiles = 2,
        MaxFiles = 50,
    };

    public ToolResult Run(ToolRequest request)
    {
        var merged = new PdfDocument();
        foreach (InputFile file in request.Files)
        {
            merged.ImportPages(request.Open(file).Pages);
            Pdf.CheckPages(merged, request.Limits, "The merged file");
        }

        merged.Info.Title = Pdf.BaseName(request.Files[0]);
        return Pdf.Result("merged.pdf", merged);
    }
}

/// <summary>One PDF into several: every few pages, or by ranges. Sent back as a ZIP file.</summary>
internal sealed class SplitTool : IPdfTool
{
    public ToolInfo Info { get; } = new("split", "Split", Categories.Pages, "Cut a PDF into several files: every few pages, or by page ranges.")
    {
        Output = "zip",
        Options =
        [
            new("mode", "Split", OptionKind.Choice)
            {
                Default = "every",
                Choices = [new("every", "Every few pages"), new("ranges", "By page ranges")],
            },
            new("every", "Pages per file", OptionKind.Number) { Default = "1", When = "mode=every" },
            new("ranges", "Page ranges", OptionKind.Pages) { When = "mode=ranges", Help = "One file for each, such as 1-3, 4-6, 7." },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        int count = document.Pages.Count;
        IReadOnlyList<IReadOnlyList<int>> parts = request.Text("mode") switch
        {
            null or "every" => Every(request.Number("every", 1, 1, Math.Max(1, count)), count),
            "ranges" => PageRanges.Groups(request.RequiredText("ranges"), count),
            string other => throw new ToolException($"\"mode\" must be \"every\" or \"ranges\", not \"{other}\"."),
        };

        string name = Pdf.BaseName(request.File);
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            int number = 0;
            foreach (IReadOnlyList<int> pages in parts)
            {
                number++;
                string label = pages.Count == 1 ? $"{pages[0] + 1}" : $"{pages[0] + 1}-{pages[^1] + 1}";
                ZipArchiveEntry entry = archive.CreateEntry($"{name}-{number:D3}-p{label}.pdf", CompressionLevel.Fastest);
                using Stream output = entry.Open();
                document.ExtractPages(pages).Save(output);
            }
        }

        return new ToolResult($"{name}-split.zip", "application/zip", zip.ToArray()) { Report = new { files = parts.Count } };
    }

    private static List<IReadOnlyList<int>> Every(int size, int count) =>
        Enumerable.Range(0, (count + size - 1) / size)
            .Select(i => (IReadOnlyList<int>)Enumerable.Range(i * size, Math.Min(size, count - (i * size))).ToList())
            .ToList();
}

/// <summary>A page of the page editor: which page of the file, and how much to turn it.</summary>
internal sealed record PageOrderEntry(int Page, int Rotate = 0);

/// <summary>The page editor's result: the pages to keep, in their new order, each perhaps turned.</summary>
internal sealed class OrganizeTool : IPdfTool
{
    public ToolInfo Info { get; } = new("organize", "Organize pages", Categories.Pages, "Reorder, rotate and delete pages by dragging thumbnails.")
    {
        Screen = "organize",
        Options =
        [
            new("pages", "New page order", OptionKind.Json)
            {
                Required = true,
                Widget = "page-order",
                Help = "The pages to keep, in order, as [{\"page\": 3, \"rotate\": 90}, {\"page\": 1}]. Pages count from 1.",
            },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        int count = document.Pages.Count;
        IReadOnlyList<PageOrderEntry> order = request.Json<List<PageOrderEntry>>("pages");
        if (order.Count == 0)
        {
            throw new ToolException("Keep at least one page.");
        }

        var seen = new HashSet<int>();
        foreach (PageOrderEntry entry in order)
        {
            if (entry.Page < 1 || entry.Page > count)
            {
                throw new ToolException($"Page {entry.Page} doesn't exist: the file has {count} pages.");
            }

            if (!seen.Add(entry.Page))
            {
                throw new ToolException($"Page {entry.Page} is listed twice.");
            }

            if (entry.Rotate % 90 != 0)
            {
                throw new ToolException($"Page {entry.Page} can only turn by a multiple of 90 degrees.");
            }
        }

        // Rotate first, while indices are still the file's own; then remove what goes, then move into order.
        foreach (PageOrderEntry entry in order.Where(e => e.Rotate != 0))
        {
            PdfPage page = document.Pages[entry.Page - 1];
            page.Rotation = (((page.Rotation + entry.Rotate) % 360) + 360) % 360;
        }

        document.RemovePages(Enumerable.Range(0, count).Where(i => !seen.Contains(i + 1)).ToList());
        var current = Enumerable.Range(1, count).Where(seen.Contains).ToList();
        for (int target = 0; target < order.Count; target++)
        {
            int from = current.IndexOf(order[target].Page);
            if (from != target)
            {
                document.MovePage(from, target);
                current.RemoveAt(from);
                current.Insert(target, order[target].Page);
            }
        }

        return Pdf.Result(Pdf.Named(request.File, "organized"), document);
    }
}

/// <summary>Turns pages by a quarter, a half or three quarters.</summary>
internal sealed class RotateTool : IPdfTool
{
    public ToolInfo Info { get; } = new("rotate", "Rotate", Categories.Pages, "Turn all pages or some of them.")
    {
        Options =
        [
            new("angle", "Turn", OptionKind.Choice)
            {
                Default = "90",
                Choices = [new("90", "90° clockwise"), new("180", "180°"), new("270", "90° counterclockwise")],
            },
            new("pages", "Pages", OptionKind.Pages) { Default = "all", Help = "Such as 1-3, 5, or all." },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        int angle = request.Text("angle") switch
        {
            null or "90" => 90,
            "180" => 180,
            "270" or "-90" => 270,
            string other => throw new ToolException($"\"angle\" must be 90, 180 or 270, not \"{other}\"."),
        };

        foreach (int index in PageRanges.Parse(request.Text("pages"), document.Pages.Count))
        {
            PdfPage page = document.Pages[index];
            page.Rotation = (page.Rotation + angle) % 360;
        }

        return Pdf.Result(Pdf.Named(request.File, "rotated"), document);
    }
}

/// <summary>Deletes pages; the rest stay as they were, with their links, bookmarks and form fields.</summary>
internal sealed class RemovePagesTool : IPdfTool
{
    public ToolInfo Info { get; } = new("remove-pages", "Remove pages", Categories.Pages, "Delete pages you don't need.")
    {
        Options = [new("pages", "Pages to remove", OptionKind.Pages) { Required = true, Help = "Such as 2, 5-7, last." }],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        IReadOnlyList<int> pages = PageRanges.Parse(request.RequiredText("pages"), document.Pages.Count);
        if (pages.Count >= document.Pages.Count)
        {
            throw new ToolException("A PDF needs at least one page: leave one.");
        }

        document.RemovePages(pages);
        return Pdf.Result(Pdf.Named(request.File, "trimmed"), document);
    }
}

/// <summary>Copies some pages into a new file.</summary>
internal sealed class ExtractPagesTool : IPdfTool
{
    public ToolInfo Info { get; } = new("extract-pages", "Extract pages", Categories.Pages, "Copy some pages into a new PDF, in the order you list them.")
    {
        Options = [new("pages", "Pages to keep", OptionKind.Pages) { Required = true, Help = "Such as 1-3, 8, last." }],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        IReadOnlyList<int> pages = PageRanges.Parse(request.RequiredText("pages"), document.Pages.Count);
        return Pdf.Result(Pdf.Named(request.File, "extract"), document.ExtractPages(pages));
    }
}

/// <summary>Where a page label style starts, as the page labels tool takes it.</summary>
internal sealed record PageLabelRange(int Page, PageNumberStyle Style = PageNumberStyle.Decimal, string? Prefix = null, int Start = 1);

/// <summary>The numbers a viewer shows for pages, such as i, ii, iii for a preface and 1, 2, 3 after it.</summary>
internal sealed class PageLabelsTool : IPdfTool
{
    public ToolInfo Info { get; } = new("page-labels", "Page labels", Categories.Pages, "Set the page numbers viewers show, such as i, ii for a preface and 1, 2 after it.")
    {
        Options =
        [
            new("labels", "Label ranges", OptionKind.Json)
            {
                Required = true,
                Widget = "page-labels",
                Help = "Where each style starts, as [{\"page\": 1, \"style\": \"lowerRoman\"}, {\"page\": 5, \"style\": \"decimal\", \"prefix\": \"A-\", \"start\": 1}].",
            },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        IReadOnlyList<PageLabelRange> ranges = request.Json<List<PageLabelRange>>("labels");
        if (ranges.Count == 0)
        {
            throw new ToolException("Give at least one label range.");
        }

        foreach (PageLabelRange range in ranges)
        {
            if (range.Page < 1 || range.Page > document.Pages.Count)
            {
                throw new ToolException($"Page {range.Page} doesn't exist: the file has {document.Pages.Count} pages.");
            }

            if (range.Start < 1)
            {
                throw new ToolException("Labels start at 1 or higher.");
            }

            document.SetPageLabel(range.Page - 1, range.Style, string.IsNullOrEmpty(range.Prefix) ? null : range.Prefix, range.Start);
        }

        var labels = Enumerable.Range(0, Math.Min(document.Pages.Count, 20)).Select(document.GetPageLabel).ToList();
        return Pdf.Result(Pdf.Named(request.File, "labeled"), document, new { firstLabels = labels });
    }
}
