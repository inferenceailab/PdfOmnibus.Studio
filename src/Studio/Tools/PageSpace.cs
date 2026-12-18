using PdfOmnibus.Content;
using PdfOmnibus.Objects;

namespace PdfOmnibus.Studio.Tools;

/// <summary>
/// A page as a viewer shows it: its crop box within its media box, turned as /Rotate says. After <see cref="Begin"/>,
/// (0, 0) is the bottom-left corner of what the viewer shows and text drawn there is upright, whatever the page's
/// own coordinates are.
/// </summary>
internal readonly record struct PageSpace(double Width, double Height, double A, double B, double C, double D, double E, double F)
{
    public static PageSpace Of(PdfDocument document, PdfPage page)
    {
        Box box = Visible(document, page);
        double w = box.Right - box.Left, h = box.Top - box.Bottom;

        // The viewer turns the page clockwise; drawing turns the other way first, so it comes out upright.
        return page.Rotation switch
        {
            90 => new(h, w, 0, 1, -1, 0, box.Right, box.Bottom),
            180 => new(w, h, -1, 0, 0, -1, box.Right, box.Top),
            270 => new(h, w, 0, -1, 1, 0, box.Left, box.Top),
            _ => new(w, h, 1, 0, 0, 1, box.Left, box.Bottom),
        };
    }

    /// <summary>The part of the page a viewer shows, in the page's own coordinates: its crop box within its media box.</summary>
    public static Box Visible(PdfDocument document, PdfPage page)
    {
        var media = new Box(page.Left, page.Bottom, page.Left + page.Width, page.Bottom + page.Height);
        return Inherited(document, page, "CropBox") is { } crop && crop.Intersect(media) is { } visible ? visible : media;
    }

    /// <summary>Saves the graphics state and moves to the shown page's coordinates; end with RestoreState.</summary>
    public ContentBuilder Begin(ContentBuilder content) => content.SaveState().Transform(A, B, C, D, E, F);

    /// <summary>The page's own crop box, or its nearest ancestor's in the page tree (ISO 32000-1, 7.7.3.4).</summary>
    public static Box? Inherited(PdfDocument document, PdfPage page, string key)
    {
        PdfDictionary? node = page.Dictionary;
        for (int depth = 0; node is not null && depth < 64; depth++)
        {
            if (document.Objects.Resolve<PdfArray>(node[key]) is { Count: 4 } array)
            {
                double[] n = new double[4];
                for (int i = 0; i < 4; i++)
                {
                    if (document.Objects.Resolve<PdfNumber>(array[i]) is not { } number)
                    {
                        return null;
                    }

                    n[i] = number.ToDouble();
                }

                return new Box(Math.Min(n[0], n[2]), Math.Min(n[1], n[3]), Math.Max(n[0], n[2]), Math.Max(n[1], n[3]));
            }

            node = document.Objects.Resolve<PdfDictionary>(node["Parent"]);
        }

        return null;
    }
}

/// <summary>A rectangle in a page's own coordinates, by its edges.</summary>
internal readonly record struct Box(double Left, double Bottom, double Right, double Top)
{
    public Box? Intersect(Box other)
    {
        var result = new Box(Math.Max(Left, other.Left), Math.Max(Bottom, other.Bottom), Math.Min(Right, other.Right), Math.Min(Top, other.Top));
        return result.Right - result.Left > 1 && result.Top - result.Bottom > 1 ? result : null;
    }

    public Box Grow(double by) => new(Left - by, Bottom - by, Right + by, Top + by);
}
