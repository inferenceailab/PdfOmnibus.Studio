using PdfOmnibus.Content;
using PdfOmnibus.Objects;
using PdfOmnibus.Reading;

namespace PdfOmnibus.Studio.Tools;

/// <summary>Cuts away the edges of pages, by margins or down to their content. What is cut away stays in the file.</summary>
internal sealed class CropTool : IPdfTool
{
    public ToolInfo Info { get; } = new("crop", "Crop", Categories.Layout, "Cut away the edges of pages, or the white space around what they show.")
    {
        Options =
        [
            new("mode", "Crop", OptionKind.Choice)
            {
                Default = "content",
                Choices = [new("content", "To the content"), new("margins", "By margins")],
                Help = "Cropping hides the edges: what is under them stays in the file. To remove it for good, use Redact.",
            },
            new("padding", "Space around the content", OptionKind.Number) { Default = "12", Min = 0, Max = 500, When = "mode=content", Help = Marks.PointsHelp },
            new("top", "Top", OptionKind.Number) { Default = "36", Min = 0, Max = 5000, When = "mode=margins", Help = Marks.PointsHelp },
            new("right", "Right", OptionKind.Number) { Default = "36", Min = 0, Max = 5000, When = "mode=margins" },
            new("bottom", "Bottom", OptionKind.Number) { Default = "36", Min = 0, Max = 5000, When = "mode=margins" },
            new("left", "Left", OptionKind.Number) { Default = "36", Min = 0, Max = 5000, When = "mode=margins" },
            new("pages", "Pages", OptionKind.Pages) { Default = "all", Help = "Such as 1-3, 5, or all." },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        bool toContent = request.Text("mode") switch
        {
            null or "content" => true,
            "margins" => false,
            string other => throw new ToolException($"\"mode\" must be content or margins, not \"{other}\"."),
        };
        int padding = request.Number("padding", 12, 0, 500);
        (int top, int right, int bottom, int left) = (request.Number("top", 36, 0, 5000), request.Number("right", 36, 0, 5000), request.Number("bottom", 36, 0, 5000), request.Number("left", 36, 0, 5000));

        int cropped = 0;
        var empty = new List<int>();
        foreach (int index in PageRanges.Parse(request.Text("pages"), document.Pages.Count))
        {
            PdfPage page = document.Pages[index];
            Box visible = PageSpace.Visible(document, page);
            Box? box;
            if (toContent)
            {
                box = ContentBounds.Of(page) is { } content ? content.Grow(padding).Intersect(visible) : null;
                if (box is null)
                {
                    empty.Add(index + 1);
                    continue;
                }
            }
            else
            {
                box = Shrink(visible, page.Rotation, top, right, bottom, left)
                    ?? throw new ToolException($"The margins leave nothing of page {index + 1}, which is {Math.Round(visible.Right - visible.Left)} by {Math.Round(visible.Top - visible.Bottom)} points.");
            }

            page.Dictionary["CropBox"] = new PdfArray(new PdfReal(box.Value.Left), new PdfReal(box.Value.Bottom), new PdfReal(box.Value.Right), new PdfReal(box.Value.Top));
            cropped++;
        }

        string[] warnings = empty.Count == 0 ? [] : [$"Nothing is drawn on page {string.Join(", ", empty.Take(10))}{(empty.Count > 10 ? ", …" : "")}, so it was left as it was."];
        return Pdf.Result(Pdf.Named(request.File, "cropped"), document, new { pages = cropped, warnings });
    }

    /// <summary>The box less margins given as the page is shown: on a turned page, the shown top is another edge.</summary>
    private static Box? Shrink(Box box, int rotation, double top, double right, double bottom, double left)
    {
        // The page's own top, right, bottom and left edges, in the order the viewer shows them from the top.
        (double t, double r, double b, double l) = rotation switch
        {
            90 => (right, bottom, left, top),
            180 => (bottom, left, top, right),
            270 => (left, top, right, bottom),
            _ => (top, right, bottom, left),
        };
        return new Box(box.Left + l, box.Bottom + b, box.Right - r, box.Top - t).Intersect(box);
    }
}

/// <summary>Every page fitted onto one paper size, in proportion and centered.</summary>
internal sealed class PageSizeTool : IPdfTool
{
    public ToolInfo Info { get; } = new("page-size", "Page size", Categories.Layout, "Fit every page onto A4, Letter or another paper size, in proportion.")
    {
        Options =
        [
            new("paper", "Paper", OptionKind.Choice) { Default = "a4", Choices = Paper.Choices },
            new("orientation", "Orientation", OptionKind.Choice) { Default = "auto", Choices = [new("auto", "As each page"), new("portrait", "Portrait"), new("landscape", "Landscape")] },
            new("margin", "Margin", OptionKind.Number) { Default = "0", Min = 0, Max = 200, Help = Marks.PointsHelp },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument source = Layout.OpenFlattened(request);
        (double width, double height) paper = Paper.Size(request.Text("paper") ?? "a4", allowSame: false);
        string orientation = Layout.Orientation(request.Text("orientation"));
        double margin = request.Number("margin", 0, 0, 200);

        PdfDocument result = Layout.NewFrom(source);
        foreach (PdfPage page in source.Pages)
        {
            PdfPageForm form = result.ImportPageAsForm(page);
            bool landscape = orientation == "landscape" || (orientation == "auto" && form.Width > form.Height);
            (double w, double h) = landscape ? (Math.Max(paper.width, paper.height), Math.Min(paper.width, paper.height)) : (Math.Min(paper.width, paper.height), Math.Max(paper.width, paper.height));
            PdfPage sheet = result.AddPage(new PageSize(w, h));
            Layout.Fit(sheet.Content, form, margin, margin, w - 2 * margin, h - 2 * margin, border: false);
        }

        return Layout.Result(request, "resized", result, new { pages = result.Pages.Count, warnings = Layout.Lost(source) });
    }
}

/// <summary>Several pages on each sheet, in a grid, to print handouts or save paper.</summary>
internal sealed class PagesPerSheetTool : IPdfTool
{
    private static readonly Dictionary<int, (int Columns, int Rows)> Grids = new() { [2] = (2, 1), [4] = (2, 2), [6] = (3, 2), [8] = (4, 2), [9] = (3, 3), [16] = (4, 4) };

    public ToolInfo Info { get; } = new("pages-per-sheet", "Pages per sheet", Categories.Layout, "Put 2, 4 or more pages on each sheet, to print handouts or save paper.")
    {
        Options =
        [
            new("perSheet", "Pages per sheet", OptionKind.Choice) { Default = "2", Choices = Grids.Keys.Select(n => new Choice($"{n}", $"{n} pages")).ToList() },
            new("paper", "Paper", OptionKind.Choice) { Default = "same", Choices = [new("same", "As the first page"), .. Paper.Choices] },
            new("orientation", "Orientation", OptionKind.Choice) { Default = "auto", Choices = [new("auto", "Whichever fits best"), new("portrait", "Portrait"), new("landscape", "Landscape")] },
            new("order", "Order", OptionKind.Choice) { Default = "across", Choices = [new("across", "Across, then down"), new("down", "Down, then across")] },
            new("border", "Draw a line around each page", OptionKind.Boolean) { Default = "false" },
            new("margin", "Margin", OptionKind.Number) { Default = "18", Min = 0, Max = 200, Help = "Around the sheet; pages are half as far apart. " + Marks.PointsHelp },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument source = Layout.OpenFlattened(request);
        string count = request.Text("perSheet") ?? "2";
        (int columns, int rows) = int.TryParse(count, out int perSheet) && Grids.TryGetValue(perSheet, out var grid)
            ? grid
            : throw new ToolException($"\"perSheet\" must be one of {string.Join(", ", Grids.Keys)}, not \"{count}\".");
        string orientation = Layout.Orientation(request.Text("orientation"));
        bool down = request.Text("order") switch
        {
            null or "across" => false,
            "down" => true,
            string other => throw new ToolException($"\"order\" must be across or down, not \"{other}\"."),
        };
        bool border = request.Flag("border");
        double margin = request.Number("margin", 18, 0, 200), gap = margin / 2;

        PdfDocument result = Layout.NewFrom(source);
        List<PdfPageForm> forms = source.Pages.Select(result.ImportPageAsForm).ToList();
        (double paperWidth, double paperHeight) = request.Text("paper") is null or "same" ? (forms[0].Width, forms[0].Height) : Paper.Size(request.Text("paper")!, allowSame: false);

        // The sheet's orientation and the grid's way round that draw the first page largest.
        var layouts =
            from landscape in orientation switch { "portrait" => [false], "landscape" => [true], _ => new[] { false, true } }
            let w = landscape ? Math.Max(paperWidth, paperHeight) : Math.Min(paperWidth, paperHeight)
            let h = landscape ? Math.Min(paperWidth, paperHeight) : Math.Max(paperWidth, paperHeight)
            from turned in new[] { false, true }
            let c = turned ? rows : columns
            let r = turned ? columns : rows
            let cellWidth = (w - 2 * margin - (c - 1) * gap) / c
            let cellHeight = (h - 2 * margin - (r - 1) * gap) / r
            where cellWidth > 1 && cellHeight > 1
            select (w, h, c, r, cellWidth, cellHeight, scale: Math.Min(cellWidth / forms[0].Width, cellHeight / forms[0].Height));
        var best = layouts.OrderByDescending(l => l.scale).FirstOrDefault();
        if (best.scale <= 0)
        {
            throw new ToolException("The margin leaves no room for the pages on this paper.");
        }

        for (int first = 0; first < forms.Count; first += perSheet)
        {
            PdfPage sheet = result.AddPage(new PageSize(best.w, best.h));
            for (int i = 0; i < perSheet && first + i < forms.Count; i++)
            {
                (int column, int row) = down ? (i / best.r, i % best.r) : (i % best.c, i / best.c);
                double x = margin + column * (best.cellWidth + gap);
                double y = best.h - margin - (row + 1) * best.cellHeight - row * gap;
                Layout.Fit(sheet.Content, forms[first + i], x, y, best.cellWidth, best.cellHeight, border);
            }
        }

        return Layout.Result(request, $"{perSheet}-up", result, new { sheets = result.Pages.Count, warnings = Layout.Lost(source) });
    }
}

/// <summary>Pages arranged two to a side, so the sheets, printed on both sides and folded, read in order.</summary>
internal sealed class BookletTool : IPdfTool
{
    public ToolInfo Info { get; } = new("booklet", "Booklet", Categories.Layout, "Arrange pages to print on both sides and fold into a booklet.")
    {
        Options =
        [
            new("paper", "Paper", OptionKind.Choice) { Default = "same", Choices = [new("same", "Two pages side by side, at their size"), .. Paper.Choices], Help = "Turned to landscape, with a page on each half." },
            new("binding", "Binding", OptionKind.Choice)
            {
                Default = "left",
                Choices = [new("left", "On the left"), new("right", "On the right")],
                Help = "On the right for books that read from right to left, such as Arabic, Hebrew or Japanese.",
            },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument source = Layout.OpenFlattened(request);
        bool right = request.Text("binding") switch
        {
            null or "left" => false,
            "right" => true,
            string other => throw new ToolException($"\"binding\" must be left or right, not \"{other}\"."),
        };

        PdfDocument result = Layout.NewFrom(source);
        List<PdfPageForm> forms = source.Pages.Select(result.ImportPageAsForm).ToList();
        (double paperWidth, double paperHeight) = request.Text("paper") is null or "same" ? (forms[0].Width * 2, forms[0].Height) : Paper.Size(request.Text("paper")!, allowSame: false);
        (double w, double h) = (Math.Max(paperWidth, paperHeight), Math.Min(paperWidth, paperHeight));

        int padded = (forms.Count + 3) / 4 * 4;
        foreach ((int left, int right) side in Sides(padded))
        {
            (int first, int second) = right ? (side.right, side.left) : side;
            PdfPage sheet = result.AddPage(new PageSize(w, h));
            foreach ((int index, double x) in new[] { (first, 0.0), (second, w / 2) })
            {
                if (index < forms.Count)
                {
                    Layout.Fit(sheet.Content, forms[index], x, 0, w / 2, h, border: false);
                }
            }
        }

        return Layout.Result(request, "booklet", result, new { sheets = padded / 4, blankPages = padded - forms.Count, warnings = Layout.Lost(source) });
    }

    /// <summary>The pages on each side, left and right, front then back of each sheet: for 8 pages, 8|1, 2|7, 6|3, 4|5.</summary>
    public static IEnumerable<(int Left, int Right)> Sides(int pages)
    {
        for (int sheet = 0; sheet < pages / 4; sheet++)
        {
            yield return (pages - 1 - 2 * sheet, 2 * sheet);
            yield return (2 * sheet + 1, pages - 2 - 2 * sheet);
        }
    }
}

/// <summary>Paper sizes in points, portrait.</summary>
internal static class Paper
{
    private static readonly Dictionary<string, (double Width, double Height)> Sizes = new(StringComparer.Ordinal)
    {
        ["a4"] = (595.276, 841.890),
        ["letter"] = (612, 792),
        ["legal"] = (612, 1008),
        ["a3"] = (841.890, 1190.551),
        ["a5"] = (419.528, 595.276),
    };

    public static readonly IReadOnlyList<Choice> Choices = [new("a4", "A4"), new("letter", "Letter"), new("legal", "Legal"), new("a3", "A3"), new("a5", "A5")];

    public static (double Width, double Height) Size(string name, bool allowSame) =>
        Sizes.TryGetValue(name, out var size) ? size : throw new ToolException($"\"{name}\" isn't a paper size this tool knows: {string.Join(", ", Sizes.Keys)}{(allowSame ? " or same" : "")}.");
}

/// <summary>What the tools that build new sheets from pages share.</summary>
internal static class Layout
{
    /// <summary>The file with its form fields and comments drawn into the pages, which only the pages' content keeps.</summary>
    public static PdfDocument OpenFlattened(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        if (document.Form.NeedAppearances)
        {
            FormFonts.Use(document, request.Limits);
        }

        document.Flatten();
        return document;
    }

    public static string Orientation(string? text) => text switch
    {
        null or "auto" => "auto",
        "portrait" or "landscape" => text,
        _ => throw new ToolException($"\"orientation\" must be auto, portrait or landscape, not \"{text}\"."),
    };

    /// <summary>A new document with the source's title, author, subject, keywords, creator and creation date.</summary>
    public static PdfDocument NewFrom(PdfDocument source)
    {
        var result = new PdfDocument();
        result.Info.Title = source.Info.Title;
        result.Info.Author = source.Info.Author;
        result.Info.Subject = source.Info.Subject;
        result.Info.Keywords = source.Info.Keywords;
        result.Info.Creator = source.Info.Creator;
        result.Info.CreationDate = source.Info.CreationDate;
        return result;
    }

    /// <summary>A page drawn as large as fits in a box, in proportion and centered.</summary>
    public static void Fit(ContentBuilder content, PdfPageForm form, double x, double y, double width, double height, bool border)
    {
        double scale = Math.Min(width / form.Width, height / form.Height);
        double w = form.Width * scale, h = form.Height * scale;
        double left = x + (width - w) / 2, bottom = y + (height - h) / 2;
        content.DrawPage(form, left, bottom, w, h);
        if (border)
        {
            content.SaveState().SetStrokeColor(Color.Gray(0.6)).SetLineWidth(0.5).Rectangle(left, bottom, w, h).Stroke().RestoreState();
        }
    }

    public static ToolResult Result(ToolRequest request, string suffix, PdfDocument result, object report)
    {
        Pdf.CheckPages(result, request.Limits, "The result");
        return Pdf.Result(Pdf.Named(request.File, suffix), result, report);
    }

    /// <summary>What new sheets can't carry over: the pages' content comes along, links and bookmarks don't.</summary>
    public static List<string> Lost(PdfDocument source)
    {
        var lost = new List<string>();
        if (source.Pages.Any(page => page.Annotations.Any(annotation => annotation.Subtype == "Link")))
        {
            lost.Add("Links on the pages don't work in the result.");
        }

        if (source.Outline.Items.Count > 0)
        {
            lost.Add("The bookmarks are left out.");
        }

        return lost;
    }
}

/// <summary>The box around everything a page draws: text, images, and paths other than white fills such as a background.</summary>
internal sealed class ContentBounds : IContentListener
{
    private double _left = double.MaxValue, _bottom = double.MaxValue, _right = double.MinValue, _top = double.MinValue;

    public static Box? Of(PdfPage page)
    {
        var bounds = new ContentBounds();
        page.ReadContent(bounds);
        foreach (Letter letter in page.GetLetters())
        {
            if (!string.IsNullOrWhiteSpace(letter.Text))
            {
                bounds.Add(letter.Box.Left, letter.Box.Bottom);
                bounds.Add(letter.Box.Right, letter.Box.Top);
            }
        }

        return bounds._left <= bounds._right && bounds._bottom <= bounds._top ? new Box(bounds._left, bounds._bottom, bounds._right, bounds._top) : null;
    }

    public void ShowText(TextEvent text)
    {
    }

    public void PaintPath(PathEvent path)
    {
        if ((!path.Stroke && !path.Fill) || (path.Fill && !path.Stroke && IsWhite(path.FillColor)))
        {
            return;
        }

        double half = path.Stroke ? path.LineWidth / 2 : 0;
        foreach ((double x, double y) in path.Segments.SelectMany(segment => segment.Points))
        {
            Add(x - half, y - half);
            Add(x + half, y + half);
        }
    }

    public void DrawImage(ImageEvent image)
    {
        foreach ((double x, double y) in new[] { (0.0, 0.0), (1.0, 0.0), (0.0, 1.0), (1.0, 1.0) })
        {
            (double px, double py) = image.Ctm.Transform(x, y);
            Add(px, py);
        }
    }

    private void Add(double x, double y)
    {
        _left = Math.Min(_left, x);
        _right = Math.Max(_right, x);
        _bottom = Math.Min(_bottom, y);
        _top = Math.Max(_top, y);
    }

    private static bool IsWhite(PaintColor color) => color.Space switch
    {
        "DeviceGray" or "DeviceRGB" or "CalGray" or "CalRGB" => color.Components.All(c => c >= 0.99),
        "DeviceCMYK" => color.Components.All(c => c <= 0.01),
        _ => false,
    };
}
