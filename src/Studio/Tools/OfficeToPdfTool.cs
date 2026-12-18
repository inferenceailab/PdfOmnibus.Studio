using System.Text;

namespace PdfOmnibus.Studio.Tools;

/// <summary>
/// Word, Excel, PowerPoint and OpenDocument files to PDF, with LibreOffice. Each file type goes to one import filter,
/// so a file reaches only the reader its name promises. LibreOffice starts with a new profile for every file, set so
/// that macros never run, links aren't updated, and anything a document names by URL goes to a proxy that isn't there.
/// </summary>
internal sealed class OfficeToPdfTool(Programs programs) : IPdfTool
{
    private enum Kind
    {
        Text,
        Spreadsheet,
        Presentation,
    }

    private sealed record FileType(string Filter, Kind Kind, Func<byte[], bool> Looks);

    private static readonly Dictionary<string, FileType> Types = new(StringComparer.Ordinal)
    {
        [".docx"] = new("MS Word 2007 XML", Kind.Text, IsZip),
        [".doc"] = new("MS Word 97", Kind.Text, IsOle),
        [".odt"] = new("writer8", Kind.Text, IsZip),
        [".rtf"] = new("Rich Text Format", Kind.Text, IsRtf),
        [".xlsx"] = new("Calc MS Excel 2007 XML", Kind.Spreadsheet, IsZip),
        [".xls"] = new("MS Excel 97", Kind.Spreadsheet, IsOle),
        [".ods"] = new("calc8", Kind.Spreadsheet, IsZip),
        [".csv"] = new("Text - txt - csv (StarCalc)", Kind.Spreadsheet, IsText),
        [".pptx"] = new("Impress MS PowerPoint 2007 XML", Kind.Presentation, IsZip),
        [".ppt"] = new("MS PowerPoint 97", Kind.Presentation, IsOle),
        [".odp"] = new("impress8", Kind.Presentation, IsZip),
    };

    // LibreOffice takes 100 to 300 MB while it converts.
    private static readonly SemaphoreSlim Running = new(2);

    /// <summary>The file types the tool takes, for the file picker.</summary>
    public static string FileTypes { get; } = string.Join(",", Types.Keys);

    public ToolInfo Info { get; } = new("office-to-pdf", "Office to PDF", Categories.Convert, "Turn a Word, Excel, PowerPoint or OpenDocument file into a PDF.")
    {
        Accepts = FileKind.Office,
        Unavailable = programs.Soffice is null ? Programs.Missing("LibreOffice") : null,
        Options =
        [
            new("sheetPerPage", "Each sheet on one page", OptionKind.Boolean)
            {
                Default = "false",
                Help = "For spreadsheets: every sheet becomes one page, as large as it needs to be, instead of being cut into pages to print.",
            },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        string soffice = programs.Soffice ?? throw new ToolException(Info.Unavailable!);
        InputFile file = request.File;
        string extension = Path.GetExtension(file.Name).ToLowerInvariant();
        if (!Types.TryGetValue(extension, out FileType? type))
        {
            throw new ToolException($"{file.Name} isn't a file this tool converts. It takes {string.Join(", ", Types.Keys)}.");
        }

        if (!type.Looks(file.Data))
        {
            throw new ToolException($"{file.Name} doesn't hold what a {extension} file holds. Save it again from the program it came from.");
        }

        // The file's own name, cleaned: spreadsheets print it in their page headers.
        using var scratch = new Scratch();
        string name = Pdf.BaseName(file);
        string input = scratch.File(name + extension);
        File.WriteAllBytes(input, file.Data);
        string profile = scratch.Folder("profile");
        Directory.CreateDirectory(Path.Combine(profile, "user"));
        File.WriteAllText(Path.Combine(profile, "user", "registrymodifications.xcu"), Settings, new UTF8Encoding(false));
        string output = scratch.Folder("out");

        string filter = extension == ".csv" ? $"{type.Filter}:{Separator(file.Data)},34,76,1" : type.Filter;
        string target = type.Kind == Kind.Spreadsheet && request.Flag("sheetPerPage")
            ? """pdf:calc_pdf_Export:{"SinglePageSheets":{"type":"boolean","value":"true"}}"""
            : "pdf";
        string[] arguments =
        [
            $"-env:UserInstallation={new Uri(profile).AbsoluteUri}",
            "--headless", "--invisible", "--nodefault", "--nolockcheck", "--nologo", "--norestore",
            $"--infilter={filter}",
            "--convert-to", target,
            "--outdir", output,
            input,
        ];

        ProgramRun run;
        Running.Wait(request.Cancellation);
        try
        {
            run = programs.Run(soffice, arguments, scratch, request.Cancellation, ("SAL_USE_VCLPLUGIN", "svp"));
        }
        finally
        {
            Running.Release();
        }

        string pdf = Path.Combine(output, name + ".pdf");
        if (!File.Exists(pdf))
        {
            string why = run.LastError is { } line ? $" (LibreOffice: {line})" : "";
            throw new ToolException($"LibreOffice couldn't convert {file.Name}{why}. A file that needs a password can't be converted: remove the password in the program it came from first.");
        }

        var result = new InputFile(name + ".pdf", File.ReadAllBytes(pdf));
        PdfDocument document = request.Open(result);
        return new ToolResult(result.Name, Pdf.ContentType, result.Data) { Report = new { pages = document.Pages.Count } };
    }

    /// <summary>The field separator of a CSV file, by its first line: a comma, a semicolon or a tab, as a character code.</summary>
    private static int Separator(byte[] data)
    {
        int end = Array.IndexOf(data, (byte)'\n');
        ReadOnlySpan<byte> line = data.AsSpan(0, end < 0 ? Math.Min(data.Length, 4096) : end);
        int commas = line.Count((byte)','), semicolons = line.Count((byte)';'), tabs = line.Count((byte)'\t');
        return tabs > commas && tabs > semicolons ? 9 : semicolons > commas ? 59 : 44;
    }

    private static bool IsZip(byte[] data) => data.AsSpan().StartsWith("PK\x03\x04"u8);

    // Compound files: the older Word, Excel and PowerPoint formats.
    private static bool IsOle(byte[] data) => data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]);

    private static bool IsRtf(byte[] data) => data.AsSpan().StartsWith("{\\rtf"u8);

    private static bool IsText(byte[] data) => !data.AsSpan(0, Math.Min(data.Length, 65536)).Contains((byte)0);

    /// <summary>
    /// The settings each conversion starts with (LibreOffice's officecfg schema): no macros, and none of Python or
    /// embedded objects; links in Writer and Calc not updated on loading; links from documents blocked; and every
    /// HTTP and HTTPS request sent to a proxy on a port nothing listens on.
    /// </summary>
    private const string Settings = """
        <?xml version="1.0" encoding="UTF-8"?>
        <oor:items xmlns:oor="http://openoffice.org/2001/registry" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
        <item oor:path="/org.openoffice.Office.Common/Security/Scripting"><prop oor:name="MacroSecurityLevel" oor:op="fuse"><value>3</value></prop></item>
        <item oor:path="/org.openoffice.Office.Common/Security/Scripting"><prop oor:name="DisableMacrosExecution" oor:op="fuse"><value>true</value></prop></item>
        <item oor:path="/org.openoffice.Office.Common/Security/Scripting"><prop oor:name="DisablePythonRuntime" oor:op="fuse"><value>true</value></prop></item>
        <item oor:path="/org.openoffice.Office.Common/Security/Scripting"><prop oor:name="DisableActiveContent" oor:op="fuse"><value>true</value></prop></item>
        <item oor:path="/org.openoffice.Office.Common/Security/Scripting"><prop oor:name="BlockUntrustedRefererLinks" oor:op="fuse"><value>true</value></prop></item>
        <item oor:path="/org.openoffice.Office.Writer/Content/Update"><prop oor:name="Link" oor:op="fuse"><value>2</value></prop></item>
        <item oor:path="/org.openoffice.Office.Calc/Content/Update"><prop oor:name="Link" oor:op="fuse"><value>1</value></prop></item>
        <item oor:path="/org.openoffice.Inet/Settings"><prop oor:name="ooInetProxyType" oor:op="fuse"><value>2</value></prop></item>
        <item oor:path="/org.openoffice.Inet/Settings"><prop oor:name="ooInetNoProxy" oor:op="fuse"><value></value></prop></item>
        <item oor:path="/org.openoffice.Inet/Settings"><prop oor:name="ooInetHTTPProxyName" oor:op="fuse"><value>127.0.0.1</value></prop></item>
        <item oor:path="/org.openoffice.Inet/Settings"><prop oor:name="ooInetHTTPProxyPort" oor:op="fuse"><value>9</value></prop></item>
        <item oor:path="/org.openoffice.Inet/Settings"><prop oor:name="ooInetHTTPSProxyName" oor:op="fuse"><value>127.0.0.1</value></prop></item>
        <item oor:path="/org.openoffice.Inet/Settings"><prop oor:name="ooInetHTTPSProxyPort" oor:op="fuse"><value>9</value></prop></item>
        </oor:items>
        """;
}
