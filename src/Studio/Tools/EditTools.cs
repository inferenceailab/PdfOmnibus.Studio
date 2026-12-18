using System.Globalization;
using System.Text;
using PdfOmnibus.Content;
using PdfOmnibus.Fonts;
using PdfOmnibus.Images;
using PdfOmnibus.Text;

namespace PdfOmnibus.Studio.Tools;

/// <summary>A word such as DRAFT across the pages, or an image, turned and see-through.</summary>
internal sealed class WatermarkTool : IPdfTool
{
    public ToolInfo Info { get; } = new("watermark", "Watermark", Categories.Edit, "Write a word such as DRAFT across the pages, or lay an image over them.")
    {
        Options =
        [
            new("kind", "Watermark", OptionKind.Choice) { Default = "text", Choices = [new("text", "Text"), new("image", "Image")] },
            new("text", "Text", OptionKind.Text) { Required = true, When = "kind=text", Help = "Such as DRAFT or CONFIDENTIAL." },
            new("image", "Image", OptionKind.File) { Required = true, When = "kind=image", Accept = Marks.ImageTypes, Help = "PNG or JPEG. A PNG's transparent parts stay transparent." },
            new("color", "Color", OptionKind.Color) { Default = "#808080", When = "kind=text" },
            new("size", "Size", OptionKind.Number) { Default = "60", Min = 5, Max = 100, Help = "How much of the page it spans along its line, in percent." },
            new("angle", "Angle", OptionKind.Number) { Default = "45", Min = -180, Max = 180, Help = "In degrees, counterclockwise. 0 is level." },
            new("opacity", "Opacity", OptionKind.Number) { Default = "25", Min = 1, Max = 100, Help = "In percent. At 100 it hides what is under it." },
            new("behind", "Behind the page's content", OptionKind.Boolean) { Default = "false", Help = "It then hides nothing, but scans and pages with a white background cover it." },
            new("pages", "Pages", OptionKind.Pages) { Default = "all", Help = "Such as 1-3, 5, or all." },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        bool image = Marks.IsImage(request);
        int size = request.Number("size", 60, 5, 100);
        int angle = request.Number("angle", 45, -180, 180);
        double opacity = request.Number("opacity", 25, 1, 100) / 100.0;
        bool behind = request.Flag("behind");
        IReadOnlyList<int> pages = PageRanges.Parse(request.Text("pages"), document.Pages.Count);

        PdfImage? picture = image ? Marks.Image(request) : null;
        TextBlock? text = image ? null : Marks.Line(document, request.Limits, Marks.OneLine(request.RequiredText("text")), 100, bold: true);
        Color color = request.Color("color", "#808080");

        foreach (int index in pages)
        {
            PdfPage page = document.Pages[index];
            var space = PageSpace.Of(document, page);
            ContentBuilder content = behind ? page.Underlay : page.Content;
            double length = Chord(space.Width, space.Height, angle) * size / 100;

            space.Begin(content).SetFillOpacity(opacity).Translate(space.Width / 2, space.Height / 2).Rotate(angle);
            if (picture is not null)
            {
                double height = length * picture.Height / picture.Width;
                content.DrawImage(picture, -length / 2, -height / 2, length, height);
            }
            else
            {
                double scale = length / text!.Width;
                content.Scale(scale, scale).SetFillColor(color).DrawText(text, -text.Width / 2, text.Height / 2);
            }

            content.RestoreState();
        }

        return Pdf.Result(Pdf.Named(request.File, "watermarked"), document, new { pages = pages.Count });
    }

    /// <summary>The length of the line through the middle of a page at an angle, from edge to edge.</summary>
    private static double Chord(double width, double height, double angle)
    {
        double radians = angle * Math.PI / 180;
        double cos = Math.Abs(Math.Cos(radians)), sin = Math.Abs(Math.Sin(radians));
        return Math.Min(cos < 1e-9 ? double.MaxValue : width / cos, sin < 1e-9 ? double.MaxValue : height / sin);
    }
}

/// <summary>Text such as APPROVED, or an image such as a logo, in a corner or the middle of pages.</summary>
internal sealed class StampTool : IPdfTool
{
    public ToolInfo Info { get; } = new("stamp", "Stamp", Categories.Edit, "Put text such as APPROVED, or an image such as a logo, on pages, where you choose.")
    {
        Options =
        [
            new("kind", "Stamp", OptionKind.Choice) { Default = "text", Choices = [new("text", "Text"), new("image", "Image")] },
            new("text", "Text", OptionKind.Text)
            {
                Required = true,
                When = "kind=text",
                Help = "{page} becomes the page number, {pages} the number of pages and {date} today's date, such as \"Received {date}\".",
            },
            new("image", "Image", OptionKind.File) { Required = true, When = "kind=image", Accept = Marks.ImageTypes, Help = "PNG or JPEG." },
            new("position", "Position", OptionKind.Choice) { Default = "top-right", Choices = Placement.Choices },
            new("fontSize", "Text size", OptionKind.Number) { Default = "16", Min = 4, Max = 144, When = "kind=text", Help = "In points." },
            new("width", "Width", OptionKind.Number) { Default = "120", Min = 8, Max = 2000, When = "kind=image", Help = Marks.PointsHelp },
            new("color", "Color", OptionKind.Color) { Default = "#B3261E", When = "kind=text" },
            new("border", "Draw a box around the text", OptionKind.Boolean) { Default = "true", When = "kind=text" },
            new("opacity", "Opacity", OptionKind.Number) { Default = "100", Min = 1, Max = 100, Help = "In percent." },
            new("margin", "Distance from the edges", OptionKind.Number) { Default = "36", Min = 0, Max = 1000, Help = Marks.PointsHelp },
            new("pages", "Pages", OptionKind.Pages) { Default = "1", Help = "Such as 1, 1-3, last, or all." },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        IReadOnlyList<int> pages = PageRanges.Parse(request.Text("pages") ?? "1", document.Pages.Count);
        var placement = Placement.Parse(request.Text("position") ?? "top-right");
        double margin = request.Number("margin", 36, 0, 1000);
        double opacity = request.Number("opacity", 100, 1, 100) / 100.0;

        if (Marks.IsImage(request))
        {
            PdfImage picture = Marks.Image(request);
            double width = request.Number("width", 120, 8, 2000);
            double height = width * picture.Height / picture.Width;
            foreach (int index in pages)
            {
                var space = PageSpace.Of(document, document.Pages[index]);
                (double x, double y) = placement.Center(space, width, height, margin);
                space.Begin(document.Pages[index].Content).SetFillOpacity(opacity).DrawImage(picture, x - width / 2, y - height / 2, width, height).RestoreState();
            }
        }
        else
        {
            var style = new LabelStyle(request.Number("fontSize", 16, 4, 144), request.Color("color", "#B3261E"), opacity, request.Flag("border", true), Bold: true);
            Marks.Label(document, request.Limits, pages, request.RequiredText("text"), 1, placement, margin, style);
        }

        return Pdf.Result(Pdf.Named(request.File, "stamped"), document, new { pages = pages.Count });
    }
}

/// <summary>Numbers on the pages, such as "Page 3 of 10", counted over the pages chosen.</summary>
internal sealed class PageNumbersTool : IPdfTool
{
    public ToolInfo Info { get; } = new("page-numbers", "Page numbers", Categories.Edit, "Number the pages, such as \"Page 3 of 10\", at the bottom or the top.")
    {
        Options =
        [
            new("format", "Format", OptionKind.Choice)
            {
                Default = "{page}",
                Choices =
                [
                    new("{page}", "1, 2, 3"), new("Page {page}", "Page 1, Page 2"), new("Page {page} of {pages}", "Page 1 of 10"),
                    new("{page} / {pages}", "1 / 10"), new("- {page} -", "- 1 -"), new("custom", "Your own"),
                ],
            },
            new("custom", "Your own format", OptionKind.Text) { Required = true, When = "format=custom", Help = "{page} becomes the number and {pages} the last number, such as \"Sheet {page}\"." },
            new("position", "Position", OptionKind.Choice)
            {
                Default = "bottom-center",
                Choices = Placement.Choices.Where(c => !c.Value.StartsWith("middle", StringComparison.Ordinal) && c.Value != "center").ToList(),
            },
            new("start", "First number", OptionKind.Number) { Default = "1", Min = 0, Max = 100000 },
            new("fontSize", "Text size", OptionKind.Number) { Default = "10", Min = 4, Max = 72, Help = "In points." },
            new("color", "Color", OptionKind.Color) { Default = "#000000" },
            new("margin", "Distance from the edges", OptionKind.Number) { Default = "28", Min = 0, Max = 1000, Help = Marks.PointsHelp },
            new("pages", "Pages", OptionKind.Pages) { Default = "all", Help = "The pages that get a number, such as 2- to leave out a cover. The first of them gets the first number." },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        string format = request.Text("format") is "custom" ? request.RequiredText("custom") : request.Text("format") ?? "{page}";
        IReadOnlyList<int> pages = PageRanges.Parse(request.Text("pages"), document.Pages.Count);
        var placement = Placement.Parse(request.Text("position") ?? "bottom-center");
        var style = new LabelStyle(request.Number("fontSize", 10, 4, 72), request.Color("color", "#000000"), 1, Border: false, Bold: false);
        Marks.Label(document, request.Limits, pages, format, request.Number("start", 1, 0, 100000), placement, request.Number("margin", 28, 0, 1000), style);
        return Pdf.Result(Pdf.Named(request.File, "numbered"), document, new { pages = pages.Count });
    }
}

/// <summary>Where a stamp goes: -1 left or bottom, 0 the middle, 1 right or top.</summary>
internal readonly record struct Placement(int Horizontal, int Vertical)
{
    public static readonly IReadOnlyList<Choice> Choices =
    [
        new("top-left", "Top left"), new("top-center", "Top center"), new("top-right", "Top right"),
        new("middle-left", "Middle left"), new("center", "Center"), new("middle-right", "Middle right"),
        new("bottom-left", "Bottom left"), new("bottom-center", "Bottom center"), new("bottom-right", "Bottom right"),
    ];

    public static Placement Parse(string text) => text switch
    {
        "top-left" => new(-1, 1),
        "top-center" => new(0, 1),
        "top-right" => new(1, 1),
        "middle-left" => new(-1, 0),
        "center" => new(0, 0),
        "middle-right" => new(1, 0),
        "bottom-left" => new(-1, -1),
        "bottom-center" => new(0, -1),
        "bottom-right" => new(1, -1),
        _ => throw new ToolException($"\"position\" must be one of {string.Join(", ", Choices.Select(c => c.Value))}, not \"{text}\"."),
    };

    /// <summary>The middle of a box of the given size, placed on the shown page that far from the edges it is near.</summary>
    public (double X, double Y) Center(PageSpace page, double width, double height, double margin) =>
        (Horizontal switch { < 0 => margin + width / 2, > 0 => page.Width - margin - width / 2, _ => page.Width / 2 },
         Vertical switch { < 0 => margin + height / 2, > 0 => page.Height - margin - height / 2, _ => page.Height / 2 });
}

internal sealed record LabelStyle(double FontSize, Color Color, double Opacity, bool Border, bool Bold);

/// <summary>What the watermark, stamp and page number tools share: fonts, images and labels.</summary>
internal static class Marks
{
    public const string ImageTypes = ".png,.jpg,.jpeg";

    public const string PointsHelp = "In points: 72 points are an inch, about 25 mm.";

    public static bool IsImage(ToolRequest request) => request.Text("kind") switch
    {
        null or "text" => false,
        "image" => true,
        string other => throw new ToolException($"\"kind\" must be text or image, not \"{other}\"."),
    };

    public static PdfImage Image(ToolRequest request)
    {
        InputFile file = request.OptionFile("image") ?? throw new ToolException("Choose an image: a PNG or JPEG file.");
        try
        {
            return PdfImage.Load(file.Data);
        }
        catch (Exception error) when (error is FormatException or NotSupportedException or InvalidDataException)
        {
            throw new ToolException($"{file.Name} can't be read as a PNG or JPEG image: {error.Message}");
        }
    }

    public static string OneLine(string text) => string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();

    /// <summary>
    /// Text laid out in lines as wide as their widest, centered: in Helvetica, or with the fallback fonts
    /// (<see cref="StudioOptions.FallbackFonts"/>) for what Helvetica lacks, embedded only then.
    /// </summary>
    public static TextBlock Line(PdfDocument document, StudioOptions options, string text, double size, bool bold)
    {
        if (text.Length > 500)
        {
            throw new ToolException("The text is too long: at most 500 characters.");
        }

        Font main = bold ? StandardFont.HelveticaBold : StandardFont.Helvetica;
        List<Font> fallbacks = [];
        if (!main.CanShow(text))
        {
            fallbacks.AddRange(options.FormFonts.Select(source => (Font)document.EmbedFont(source)));
            foreach (Rune rune in text.EnumerateRunes())
            {
                string character = rune.ToString();
                if (!Rune.IsWhiteSpace(rune) && !Rune.IsControl(rune) && !main.CanShow(character) && !fallbacks.Any(f => f.CanShow(character)))
                {
                    throw new ToolException($"No font here has the character \"{character}\" (U+{rune.Value:X4}).");
                }
            }
        }

        var style = new TextStyle(main, size) { Fallbacks = fallbacks, Alignment = TextAlignment.Center };
        double width = TextBlock.Create(text, style, 1_000_000).Lines.Max(line => line.Width);
        return TextBlock.Create(text, style, Math.Max(width, 1) + 0.01);
    }

    /// <summary>Text with {page}, {pages} and {date} filled in, on each page chosen, numbered from <paramref name="first"/>.</summary>
    public static void Label(PdfDocument document, StudioOptions options, IReadOnlyList<int> pages, string template, int first, Placement placement, double margin, LabelStyle style)
    {
        string date = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string last = (first + pages.Count - 1).ToString(CultureInfo.InvariantCulture);
        TextBlock? fixedText = template.Contains("{page", StringComparison.Ordinal) ? null : Line(document, options, Fill(template, "", last, date), style.FontSize, style.Bold);
        double padding = style.Border ? style.FontSize * 0.35 : 0;
        double lineWidth = Math.Max(0.75, style.FontSize / 14);

        for (int i = 0; i < pages.Count; i++)
        {
            PdfPage page = document.Pages[pages[i]];
            TextBlock text = fixedText ?? Line(document, options, Fill(template, (first + i).ToString(CultureInfo.InvariantCulture), last, date), style.FontSize, style.Bold);
            var space = PageSpace.Of(document, page);
            double width = text.Width + 2 * padding, height = text.Height + 2 * padding;
            (double x, double y) = placement.Center(space, width, height, margin);

            ContentBuilder content = space.Begin(page.Content).SetFillOpacity(style.Opacity).SetStrokeOpacity(style.Opacity).SetFillColor(style.Color);
            content.DrawText(text, x - text.Width / 2, y + text.Height / 2);
            if (style.Border)
            {
                content.SetStrokeColor(style.Color).SetLineWidth(lineWidth).Rectangle(x - width / 2, y - height / 2, width, height).Stroke();
            }

            content.RestoreState();
        }
    }

    private static string Fill(string template, string page, string pages, string date) =>
        template.Replace("{page}", page, StringComparison.Ordinal).Replace("{pages}", pages, StringComparison.Ordinal).Replace("{date}", date, StringComparison.Ordinal);
}
