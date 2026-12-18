using System.IO.Compression;
using System.Text;
using PdfOmnibus.Studio.Tools;

namespace PdfOmnibus.Studio.Tests;

/// <summary>One run of a program, as the <see cref="FakeRunner"/> saw it.</summary>
internal sealed record ProgramCall(string Program, IReadOnlyList<string> Arguments, string Folder, IReadOnlyDictionary<string, string> Environment)
{
    /// <summary>The value after an argument such as --outdir.</summary>
    public string After(string argument) => Arguments[Arguments.ToList().IndexOf(argument) + 1];

    /// <summary>The value of an argument written as --name=value.</summary>
    public string Value(string prefix) => Arguments.Single(a => a.StartsWith(prefix, StringComparison.Ordinal))[prefix.Length..];
}

/// <summary>
/// Stands in for the outside programs: records each run, then does what the test says, such as writing the PDF
/// LibreOffice would write. What it does runs while the request's folder still exists.
/// </summary>
internal sealed class FakeRunner(Func<ProgramCall, ProgramRun> act) : IProgramRunner
{
    public List<ProgramCall> Calls { get; } = [];

    public ProgramRun Run(string program, IReadOnlyList<string> arguments, string folder, IReadOnlyDictionary<string, string> environment, TimeSpan timeout, CancellationToken cancellation)
    {
        var call = new ProgramCall(program, arguments.ToList(), folder, new Dictionary<string, string>(environment));
        Calls.Add(call);
        return act(call);
    }

    /// <summary>Programs that all "exist", run by this runner, with Tesseract knowing German and English, in its order (by code).</summary>
    public Programs Programs => new("/usr/bin/soffice", "/usr/bin/pdftoppm", "/usr/bin/tesseract", this, TimeSpan.FromSeconds(30), ["deu", "eng"]);

    public static ProgramRun Done => new(0, "", "");
}

/// <summary>
/// A test that runs real outside programs. Where they aren't installed it is skipped, unless the environment variable
/// STUDIO_TEST_PROGRAMS is "required", as in CI's job that installs them: there it fails instead.
/// </summary>
public sealed class ProgramsFactAttribute : FactAttribute
{
    public ProgramsFactAttribute(params string[] programs)
    {
        string[] missing = programs.Where(p => Tools.Programs.Locate(p) is null).ToArray();
        if (missing.Length > 0 && Environment.GetEnvironmentVariable("STUDIO_TEST_PROGRAMS") != "required")
        {
            Skip = $"Needs {string.Join(", ", missing)}, which isn't installed here.";
        }
    }
}

/// <summary>The smallest Office files that hold some text, written the way the formats say.</summary>
internal static class OfficeFiles
{
    public static byte[] Docx(string text) => Zip(
        ("[Content_Types].xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>
            """),
        ("_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
            """),
        ("word/document.xml", $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>{text}</w:t></w:r></w:p></w:body></w:document>
            """));

    /// <summary>An OpenDocument text with a paragraph and, after it, pictures linked by these URLs.</summary>
    public static byte[] Odt(string text, params string[] linkedPictures)
    {
        var frames = new StringBuilder();
        for (int i = 0; i < linkedPictures.Length; i++)
        {
            frames.Append($"""<draw:frame draw:name="picture{i}" text:anchor-type="as-char" svg:width="3cm" svg:height="3cm"><draw:image xlink:href="{linkedPictures[i]}" xlink:type="simple" xlink:show="embed" xlink:actuate="onLoad"/></draw:frame>""");
        }

        return Zip(
            ("mimetype", "application/vnd.oasis.opendocument.text"),
            ("META-INF/manifest.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <manifest:manifest xmlns:manifest="urn:oasis:names:tc:opendocument:xmlns:manifest:1.0" manifest:version="1.2"><manifest:file-entry manifest:full-path="/" manifest:media-type="application/vnd.oasis.opendocument.text"/><manifest:file-entry manifest:full-path="content.xml" manifest:media-type="text/xml"/></manifest:manifest>
                """),
            ("content.xml", $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0" xmlns:xlink="http://www.w3.org/1999/xlink" xmlns:svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0" office:version="1.2"><office:body><office:text><text:p>{text}</text:p><text:p>{frames}</text:p></office:text></office:body></office:document-content>
                """));
    }

    // The first entry, mimetype for OpenDocument, is stored uncompressed, as that format asks.
    private static byte[] Zip(params (string Name, string Text)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (int i = 0; i < entries.Length; i++)
            {
                ZipArchiveEntry entry = zip.CreateEntry(entries[i].Name, i == 0 ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
                using Stream data = entry.Open();
                data.Write(new UTF8Encoding(false).GetBytes(entries[i].Text));
            }
        }

        return stream.ToArray();
    }
}
