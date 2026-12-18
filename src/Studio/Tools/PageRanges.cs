using System.Globalization;

namespace PdfOmnibus.Studio.Tools;

/// <summary>
/// Page numbers as people write them: "1-3, 5, 8-", "-4", "last", "odd", "even", or "all" (also when empty).
/// Numbers count from 1; the results are 0-based page indices.
/// </summary>
internal static class PageRanges
{
    /// <summary>The pages a list names, in the order it names them, each once.</summary>
    public static IReadOnlyList<int> Parse(string? text, int pageCount)
    {
        var pages = new List<int>();
        var seen = new HashSet<int>();
        foreach (IReadOnlyList<int> group in Groups(text, pageCount))
        {
            foreach (int page in group)
            {
                if (seen.Add(page))
                {
                    pages.Add(page);
                }
            }
        }

        return pages;
    }

    /// <summary>Each comma-separated part on its own, such as the files "1-3, 4-6" splits into.</summary>
    public static IReadOnlyList<IReadOnlyList<int>> Groups(string? text, int pageCount)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return [Enumerable.Range(0, pageCount).ToList()];
        }

        var groups = new List<IReadOnlyList<int>>();
        foreach (string raw in text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string part = raw.ToLowerInvariant();
            groups.Add(part switch
            {
                "all" => Enumerable.Range(0, pageCount).ToList(),
                "odd" => Enumerable.Range(0, pageCount).Where(i => i % 2 == 0).ToList(),
                "even" => Enumerable.Range(0, pageCount).Where(i => i % 2 == 1).ToList(),
                _ => Range(part, raw, pageCount),
            });
        }

        if (groups.Count == 0)
        {
            throw new ToolException("Name at least one page.");
        }

        return groups;
    }

    private static List<int> Range(string part, string raw, int pageCount)
    {
        int dash = part.IndexOf('-', StringComparison.Ordinal);
        if (dash < 0)
        {
            int page = Number(part, raw, pageCount);
            return [page - 1];
        }

        int first = dash == 0 ? 1 : Number(part[..dash], raw, pageCount);
        int last = dash == part.Length - 1 ? pageCount : Number(part[(dash + 1)..], raw, pageCount);
        int step = first <= last ? 1 : -1;
        var pages = new List<int>();
        for (int page = first; page != last + step; page += step)
        {
            pages.Add(page - 1);
        }

        return pages;
    }

    private static int Number(string text, string raw, int pageCount)
    {
        string trimmed = text.Trim();
        if (trimmed == "last")
        {
            return pageCount;
        }

        if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out int page))
        {
            throw new ToolException($"\"{raw}\" isn't a page or a range of pages, such as 3 or 2-5.");
        }

        if (page < 1 || page > pageCount)
        {
            throw new ToolException($"Page {page} doesn't exist: the file has {pageCount} page{(pageCount == 1 ? "" : "s")}.");
        }

        return page;
    }
}
