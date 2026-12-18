using PdfOmnibus.Html;

namespace PdfOmnibus.Studio.Tools;

/// <summary>
/// Refuses uploaded HTML that points at anything but itself. PdfOmnibus loads images, fonts and stylesheets from local
/// files, which on a server are the server's files: an uploaded page could otherwise put one of them into its PDF.
/// Only data: URLs and links within the page pass. The check runs on the document the renderer gets, so what it sees
/// is what will be rendered.
/// </summary>
internal static class HtmlGuard
{
    // Attributes that load something. href only loads on elements other than a and area, whose links stay links.
    private static readonly HashSet<string> Loading = new(StringComparer.OrdinalIgnoreCase)
    {
        "src", "srcset", "href", "poster", "data", "background", "lowsrc", "dynsrc", "longdesc", "codebase", "archive",
        "action", "formaction", "manifest", "icon", "profile", "cite", "xml:base",
    };

    private static readonly string[] CssLoaders = ["url(", "image-set(", "image(", "src(", "@import", "element("];

    public static void Check(HtmlDocument document)
    {
        foreach (HtmlElement element in document.Descendants())
        {
            if (element.Name is "link" or "base" or "iframe" or "frame" or "object" or "embed" or "script" || IsRefresh(element))
            {
                throw new ToolException($"<{element.Name}> isn't allowed: the HTML must carry everything it shows, with images and fonts as data: URLs.");
            }

            foreach (HtmlAttribute attribute in element.Attributes)
            {
                string name = attribute.Name;
                bool isLink = name.Equals("href", StringComparison.OrdinalIgnoreCase) && attribute.Prefix is null && element.Name is "a" or "area";
                if (!isLink && (Loading.Contains(name) || name.EndsWith("href", StringComparison.OrdinalIgnoreCase)) && !SelfContained(attribute.Value))
                {
                    throw new ToolException($"<{element.Name} {attribute.QualifiedName}=\"{Short(attribute.Value)}\"> points outside the page. Use a data: URL instead.");
                }

                if (name.Equals("style", StringComparison.OrdinalIgnoreCase))
                {
                    CheckCss(attribute.Value, $"the style of <{element.Name}>");
                }
            }

            if (element.Name == "style")
            {
                CheckCss(element.TextContent, "a <style> element");
            }
        }
    }

    private static bool IsRefresh(HtmlElement element) =>
        element.Name == "meta" && (element.GetAttribute("http-equiv")?.Trim().Equals("refresh", StringComparison.OrdinalIgnoreCase) ?? false);

    private static bool SelfContained(string value)
    {
        string trimmed = value.Trim();
        return trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase);
    }

    private static void CheckCss(string css, string where)
    {
        // CSS escapes can spell url( without the letters; nothing a print template needs uses them.
        if (css.Contains('\\', StringComparison.Ordinal))
        {
            throw new ToolException($"CSS escapes (backslashes) aren't allowed, in {where}.");
        }

        string lower = css.ToLowerInvariant();
        foreach (string loader in CssLoaders)
        {
            for (int at = lower.IndexOf(loader, StringComparison.Ordinal); at >= 0; at = lower.IndexOf(loader, at + 1, StringComparison.Ordinal))
            {
                string rest = lower[(at + loader.Length)..].TrimStart().TrimStart('"', '\'').TrimStart();
                if (loader == "@import" || !rest.StartsWith("data:", StringComparison.Ordinal))
                {
                    throw new ToolException($"{where} loads \"{Short(css[at..])}\", outside the page. Use data: URLs for images and fonts.");
                }
            }
        }
    }

    private static string Short(string text)
    {
        string line = text.ReplaceLineEndings(" ").Trim();
        return line.Length > 60 ? line[..60] + "…" : line;
    }
}
