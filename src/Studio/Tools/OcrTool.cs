using System.Text.Json;

namespace PdfOmnibus.Studio.Tools;

/// <summary>
/// Scanned pages made searchable. Poppler's pdftoppm draws each page as a viewer shows it, Tesseract reads the picture
/// into a page of invisible text, and that page is laid over the original one: the scan itself isn't touched, and the
/// text sits where the words are, so selecting and searching work as on any page with text.
/// </summary>
internal sealed class OcrTool(Programs programs) : IPdfTool
{
    // Names for Tesseract's language codes; a code not listed shows as it is.
    private static readonly Dictionary<string, string> LanguageNames = new(StringComparer.Ordinal)
    {
        ["eng"] = "English",
        ["deu"] = "German",
        ["fra"] = "French",
        ["spa"] = "Spanish",
        ["ita"] = "Italian",
        ["por"] = "Portuguese",
        ["nld"] = "Dutch",
        ["pol"] = "Polish",
        ["ces"] = "Czech",
        ["dan"] = "Danish",
        ["swe"] = "Swedish",
        ["nor"] = "Norwegian",
        ["fin"] = "Finnish",
        ["tur"] = "Turkish",
        ["ell"] = "Greek",
        ["rus"] = "Russian",
        ["ukr"] = "Ukrainian",
        ["ara"] = "Arabic",
        ["heb"] = "Hebrew",
        ["hin"] = "Hindi",
        ["chi_sim"] = "Chinese (simplified)",
        ["chi_tra"] = "Chinese (traditional)",
        ["jpn"] = "Japanese",
        ["kor"] = "Korean",
    };

    // 300 dpi reads ordinary print well. Larger pages get fewer dots per inch, so no picture has more than about
    // 40 million pixels (A3 at 300 dpi has 17 million).
    private const int Dpi = 300;
    private const double MaxPixels = 40_000_000;

    // A page with fewer letters and digits than this counts as without text, so a page number stamped on a scan
    // doesn't keep it from being read.
    private const int TextLetters = 10;

    private static readonly int Parallel = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    public ToolInfo Info { get; } = new("ocr", "Make searchable (OCR)", Categories.Convert, "Read the text in scanned pages and add it to the PDF, so it can be searched and copied.")
    {
        Unavailable = programs.Tesseract is null ? Programs.Missing("Tesseract")
            : programs.Pdftoppm is null ? Programs.Missing("Poppler's pdftoppm")
            : programs.OcrLanguages.Count == 0 ? "Tesseract on this server has no languages installed."
            : null,
        Options =
        [
            new("languages", "Languages", OptionKind.Choice)
            {
                Multiple = true,
                Default = programs.OcrLanguages.Contains("eng") ? "eng" : programs.OcrLanguages.FirstOrDefault(),
                Choices = programs.OcrLanguages.Select(code => new Choice(code, LanguageNames.GetValueOrDefault(code, code))).OrderBy(c => c.Label, StringComparer.Ordinal).ToList(),
                Help = "The languages the pages are written in. Each one more makes reading slower.",
            },
            new("pages", "Pages", OptionKind.Pages) { Default = "all", Help = "Such as 1-3, 5, or all." },
            new("redo", "Pages that have text", OptionKind.Choice)
            {
                Default = "skip",
                Choices = [new("skip", "Leave them"), new("all", "Read them too")],
                Help = "Reading a page that already has text adds its text a second time.",
            },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        if (Info.Unavailable is { } why)
        {
            throw new ToolException(why);
        }

        string languages = string.Join('+', Languages(request));
        bool all = request.Text("redo") switch
        {
            null or "skip" => false,
            "all" => true,
            string other => throw new ToolException($"\"redo\" must be skip or all, not \"{other}\"."),
        };

        PdfDocument document = request.Open(request.File);
        var read = new List<(int Index, int Dpi)>();
        var skipped = new List<int>();
        foreach (int index in PageRanges.Parse(request.Text("pages"), document.Pages.Count))
        {
            PdfPage page = document.Pages[index];
            if (!all && page.ExtractText().Count(char.IsLetterOrDigit) >= TextLetters)
            {
                skipped.Add(index + 1);
                continue;
            }

            Box box = PageSpace.Visible(document, page);
            double squareInches = (box.Right - box.Left) * (box.Top - box.Bottom) / (72.0 * 72.0);
            read.Add((index, (int)Math.Clamp(Math.Floor(Math.Sqrt(MaxPixels / squareInches)), 1, Dpi)));
        }

        if (read.Count > request.Limits.MaxOcrPages)
        {
            throw new ToolException($"OCR reads at most {request.Limits.MaxOcrPages} pages at a time, and {read.Count} were to be read. Choose fewer pages, or raise Studio__MaxOcrPages.");
        }

        var warnings = new List<string>();
        if (read.Count == 0)
        {
            // A stamp or a header is enough to count as text, so this says how to tell, and what to do then.
            string which = skipped.Count switch { 1 => "The page already has text", 2 => "Both pages already have text", int count => $"All {count} pages already have text" };
            warnings.Add($"{which}, so the file is unchanged. If searching it finds only a stamp or a header, choose \"Read them too\".");
            return new ToolResult(Pdf.Named(request.File, "ocr"), Pdf.ContentType, request.File.Data) { Report = Report(0, 0, languages, skipped, warnings) };
        }

        using var scratch = new Scratch();
        string input = scratch.File("input.pdf");
        File.WriteAllBytes(input, request.File.Data);
        var pages = new (string Pdf, int Words)[read.Count];
        try
        {
            System.Threading.Tasks.Parallel.For(0, read.Count, new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = request.Cancellation }, i =>
                pages[i] = ReadPage(scratch, input, read[i].Index + 1, read[i].Dpi, languages, request.Cancellation));
        }
        catch (AggregateException error)
        {
            // The first page that failed says why, as if the pages had been read one by one.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerExceptions[0]).Throw();
            throw;
        }

        int words = 0;
        for (int i = 0; i < read.Count; i++)
        {
            PdfPage page = document.Pages[read[i].Index];
            PdfDocument text = PdfDocument.Open(File.ReadAllBytes(pages[i].Pdf));
            PdfPageForm form = document.ImportPageAsForm(text.Pages[0]);
            PageSpace space = PageSpace.Of(document, page);
            space.Begin(page.Content).DrawPage(form, 0, 0, space.Width, space.Height).RestoreState();
            words += pages[i].Words;
            if (pages[i].Words == 0 && warnings.Count < 20)
            {
                warnings.Add($"No text was found on page {read[i].Index + 1}.");
            }
        }

        return Pdf.Result(Pdf.Named(request.File, "ocr"), document, Report(read.Count, words, languages, skipped, warnings));
    }

    private static object Report(int pages, int words, string languages, List<int> skipped, List<string> warnings) =>
        new { pages, words, languages = languages.Split('+'), skipped = skipped.Take(100), warnings };

    /// <summary>
    /// One page: pdftoppm draws what a viewer shows (the crop box, turned) in grey, and Tesseract writes a PDF page of
    /// just the text, the picture's size at its resolution, and the text alone to count the words.
    /// </summary>
    private (string Pdf, int Words) ReadPage(Scratch scratch, string input, int number, int dpi, string languages, CancellationToken cancellation)
    {
        string stem = scratch.File($"page-{number}");
        string resolution = dpi.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string page = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        ProgramRun drawn = programs.Run(programs.Pdftoppm!, ["-r", resolution, "-f", page, "-l", page, "-cropbox", "-gray", "-png", "-singlefile", input, stem], scratch, cancellation);
        if (!File.Exists(stem + ".png"))
        {
            string why = drawn.LastError is { } line ? $" (pdftoppm: {line})" : "";
            throw new ToolException($"Page {number} couldn't be drawn to read it{why}.");
        }

        ProgramRun read = programs.Run(
            programs.Tesseract!,
            [stem + ".png", stem, "-l", languages, "--dpi", resolution, "-c", "textonly_pdf=1", "pdf", "txt"],
            scratch,
            cancellation,
            ("OMP_THREAD_LIMIT", "1"));
        File.Delete(stem + ".png");
        if (!File.Exists(stem + ".pdf"))
        {
            string why = read.LastError is { } line ? $" (Tesseract: {line})" : "";
            throw new ToolException($"Page {number} couldn't be read{why}.");
        }

        string text = File.Exists(stem + ".txt") ? File.ReadAllText(stem + ".txt") : "";
        return (stem + ".pdf", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length);
    }

    /// <summary>The chosen languages, checked against the ones Tesseract has: "eng,deu", "eng+deu" or a JSON list.</summary>
    private string[] Languages(ToolRequest request)
    {
        string text = request.Text("languages")?.Trim() ?? Info.Options[0].Default!;
        string[] codes;
        if (text.StartsWith('['))
        {
            try
            {
                codes = JsonSerializer.Deserialize<string[]>(text) ?? [];
            }
            catch (JsonException)
            {
                throw new ToolException("\"languages\" must be codes such as eng,deu, or a JSON list of them.");
            }
        }
        else
        {
            codes = text.Split([',', '+', ' '], StringSplitOptions.RemoveEmptyEntries);
        }

        codes = codes.Distinct(StringComparer.Ordinal).ToArray();
        if (codes.Length == 0)
        {
            throw new ToolException("Choose at least one language.");
        }

        if (codes.FirstOrDefault(code => !programs.OcrLanguages.Contains(code)) is { } unknown)
        {
            throw new ToolException($"Tesseract on this server can't read \"{unknown}\". It has {string.Join(", ", programs.OcrLanguages)}.");
        }

        return codes;
    }
}
