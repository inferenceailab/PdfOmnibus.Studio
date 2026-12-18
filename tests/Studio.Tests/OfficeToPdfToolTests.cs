using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using PdfOmnibus.Studio.Tools;
using static PdfOmnibus.Studio.Tests.Studio;

namespace PdfOmnibus.Studio.Tests;

public sealed class OfficeToPdfToolTests
{
    /// <summary>LibreOffice as the tool sees it: writes a PDF of these pages to --outdir, and keeps the settings file it was given.</summary>
    private static (HttpClient Client, FakeRunner Runner, Func<string> Settings) Converting(int pages = 2)
    {
        string settings = "";
        var runner = new FakeRunner(call =>
        {
            string profile = new Uri(call.Value("-env:UserInstallation=")).LocalPath;
            settings = System.IO.File.ReadAllText(Path.Combine(profile, "user", "registrymodifications.xcu"));
            string name = Path.GetFileNameWithoutExtension(call.Arguments[^1]);
            System.IO.File.WriteAllBytes(Path.Combine(call.After("--outdir"), name + ".pdf"), Pages(pages));
            return FakeRunner.Done;
        });
        return (new StudioFactory().With(runner.Programs).CreateClient(), runner, () => settings);
    }

    [Fact]
    public async Task A_Word_file_becomes_a_PDF_named_like_it()
    {
        (HttpClient client, FakeRunner runner, _) = Converting(pages: 2);

        Answer answer = await Run(client, "office-to-pdf", [File("Quarterly report.docx", OfficeFiles.Docx("Sales"))]);

        Assert.Equal(2, answer.Pdf().Pages.Count);
        Assert.Equal("Quarterly report.pdf", answer.FileName);
        Assert.Equal(2, answer.Report!.Value.GetProperty("pages").GetInt32());
        ProgramCall call = Assert.Single(runner.Calls);
        Assert.Equal("/usr/bin/soffice", call.Program);
        Assert.Equal("MS Word 2007 XML", call.Value("--infilter="));
        Assert.Equal("pdf", call.After("--convert-to"));
        Assert.Contains("--headless", call.Arguments);

        // The program gets the file in the request's own folder, under its name with only safe characters.
        Assert.Equal(Path.Combine(call.Folder, "Quarterly report.docx"), call.Arguments[^1]);
        Assert.StartsWith(call.Folder, new Uri(call.Value("-env:UserInstallation=")).LocalPath, StringComparison.Ordinal);
        Assert.False(Directory.Exists(call.Folder), "The request's folder is deleted when it ends.");
    }

    [Theory]
    [InlineData("../../evil.docx", "evil.docx")]
    [InlineData("..docx", "document.docx")]
    [InlineData("--headless.docx", "--headless.docx")]
    [InlineData("a<b>|c.docx", "abc.docx")]
    public async Task Whatever_the_upload_is_called_the_file_stays_in_the_requests_folder(string name, string expected)
    {
        (HttpClient client, FakeRunner runner, _) = Converting();

        Answer answer = await Run(client, "office-to-pdf", [File(name, OfficeFiles.Docx("Sales"))]);

        Assert.Equal(200, answer.Status);
        ProgramCall call = Assert.Single(runner.Calls);
        Assert.Equal(Path.Combine(call.Folder, expected), call.Arguments[^1]);
    }

    [Fact]
    public async Task LibreOffice_starts_with_settings_that_keep_documents_from_running_code_or_reaching_out()
    {
        (HttpClient client, _, Func<string> settings) = Converting();

        await Run(client, "office-to-pdf", [File("a.docx", OfficeFiles.Docx("Sales"))]);

        XNamespace oor = "http://openoffice.org/2001/registry";
        Dictionary<string, string> values = XDocument.Parse(settings()).Root!.Elements("item")
            .ToDictionary(i => $"{i.Attribute(oor + "path")!.Value}/{i.Element("prop")!.Attribute(oor + "name")!.Value}", i => i.Element("prop")!.Element("value")!.Value);
        Assert.Equal("3", values["/org.openoffice.Office.Common/Security/Scripting/MacroSecurityLevel"]);
        Assert.Equal("true", values["/org.openoffice.Office.Common/Security/Scripting/DisableMacrosExecution"]);
        Assert.Equal("true", values["/org.openoffice.Office.Common/Security/Scripting/BlockUntrustedRefererLinks"]);
        Assert.Equal("2", values["/org.openoffice.Office.Writer/Content/Update/Link"]); // Writer: never
        Assert.Equal("1", values["/org.openoffice.Office.Calc/Content/Update/Link"]); // Calc: never
        Assert.Equal("2", values["/org.openoffice.Inet/Settings/ooInetProxyType"]);
        Assert.Equal("127.0.0.1", values["/org.openoffice.Inet/Settings/ooInetHTTPSProxyName"]);
        Assert.Equal("9", values["/org.openoffice.Inet/Settings/ooInetHTTPProxyPort"]);
    }

    [Fact]
    public async Task The_program_gets_none_of_the_servers_environment()
    {
        (HttpClient client, FakeRunner runner, _) = Converting();
        Environment.SetEnvironmentVariable("STUDIO_TEST_SECRET", "s3cret");
        try
        {
            await Run(client, "office-to-pdf", [File("a.docx", OfficeFiles.Docx("Sales"))]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("STUDIO_TEST_SECRET", null);
        }

        ProgramCall call = Assert.Single(runner.Calls);
        Assert.DoesNotContain("STUDIO_TEST_SECRET", call.Environment.Keys);
        Assert.Equal(call.Folder, call.Environment["HOME"]);
        Assert.Equal(call.Folder, call.Environment["TMPDIR"]);
    }

    [Theory]
    [InlineData("Name,Count\nSmoke,1\n", "44")]
    [InlineData("Name;Count\nSmoke;1\n", "59")]
    [InlineData("Name\tCount\nSmoke\t1\n", "9")]
    public async Task A_CSV_file_is_read_with_the_separator_its_first_line_uses(string csv, string separator)
    {
        (HttpClient client, FakeRunner runner, _) = Converting();

        await Run(client, "office-to-pdf", [File("counts.csv", Encoding.UTF8.GetBytes(csv))]);

        Assert.Equal($"Text - txt - csv (StarCalc):{separator},34,76,1", Assert.Single(runner.Calls).Value("--infilter="));
    }

    [Fact]
    public async Task Each_sheet_on_one_page_applies_to_spreadsheets_only()
    {
        (HttpClient client, FakeRunner runner, _) = Converting();

        await Run(client, "office-to-pdf", [File("counts.csv", "a,b\n1,2\n"u8.ToArray())], ("sheetPerPage", "true"));
        await Run(client, "office-to-pdf", [File("a.docx", OfficeFiles.Docx("Sales"))], ("sheetPerPage", "true"));

        Assert.Equal("""pdf:calc_pdf_Export:{"SinglePageSheets":{"type":"boolean","value":"true"}}""", runner.Calls[0].After("--convert-to"));
        Assert.Equal("pdf", runner.Calls[1].After("--convert-to"));
    }

    [Theory]
    [InlineData("setup.exe", "isn't a file this tool converts. It takes .docx, .doc, .odt")]
    [InlineData("report.pdf", "isn't a file this tool converts")]
    [InlineData("report.docx", "doesn't hold what a .docx file holds")]
    [InlineData("report.doc", "doesn't hold what a .doc file holds")]
    [InlineData("report.rtf", "doesn't hold what a .rtf file holds")]
    public async Task Files_that_are_not_what_their_name_says_are_refused_before_LibreOffice_sees_them(string name, string message)
    {
        (HttpClient client, FakeRunner runner, _) = Converting();

        Answer answer = await Run(client, "office-to-pdf", [File(name, "Just some text"u8.ToArray())]);

        Assert.Equal(400, answer.Status);
        Assert.Contains(message, answer.Problem, StringComparison.Ordinal);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task When_LibreOffice_writes_no_PDF_the_answer_quotes_what_it_said()
    {
        var runner = new FakeRunner(_ => new ProgramRun(0, "convert /tmp/x/document.docx -> /tmp/x/out/document.pdf\n", "Error: source file could not be loaded\n"));
        HttpClient client = new StudioFactory().With(runner.Programs).CreateClient();

        Answer answer = await Run(client, "office-to-pdf", [File("a.docx", OfficeFiles.Docx("Sales"))]);

        Assert.Equal(400, answer.Status);
        Assert.Contains("LibreOffice couldn't convert a.docx (LibreOffice: Error: source file could not be loaded)", answer.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_LibreOffice_the_tool_is_listed_as_unavailable_and_answers_501()
    {
        HttpClient client = new StudioFactory().With("Studio:Soffice", "studio-test-no-such-program").CreateClient();

        JsonElement tool = JsonDocument.Parse(await client.GetStringAsync("/api/tools")).RootElement.EnumerateArray().Single(t => t.GetProperty("id").GetString() == "office-to-pdf");
        Answer answer = await Run(client, "office-to-pdf", [File("a.docx", OfficeFiles.Docx("Sales"))]);
        Answer pipeline = await Run(client, "pipeline", [File("a.docx", OfficeFiles.Docx("Sales"))], ("steps", """[{"tool":"office-to-pdf"}]"""));

        string why = $"This tool needs LibreOffice, which this server doesn't have. The full Docker image has it: {Programs.FullImage}.";
        Assert.Equal(why, tool.GetProperty("unavailable").GetString());
        Assert.Equal(501, answer.Status);
        Assert.Equal(why, answer.Problem);
        Assert.Equal(400, pipeline.Status);
        Assert.Equal($"Step 1 (Office to PDF): {why}", pipeline.Problem);
    }

    [Fact]
    public async Task The_tool_lists_the_types_it_takes()
    {
        (HttpClient client, _, _) = Converting();

        JsonElement tool = JsonDocument.Parse(await client.GetStringAsync("/api/tools")).RootElement.EnumerateArray().Single(t => t.GetProperty("id").GetString() == "office-to-pdf");

        Assert.Equal("office", tool.GetProperty("accepts").GetString());
        Assert.Equal(".docx,.doc,.odt,.rtf,.xlsx,.xls,.ods,.csv,.pptx,.ppt,.odp", tool.GetProperty("fileTypes").GetString());
        Assert.False(tool.TryGetProperty("unavailable", out _));
    }

    [Fact]
    public async Task In_a_pipeline_it_can_only_be_the_first_step()
    {
        (HttpClient client, _, _) = Converting(pages: 3);

        Answer first = await Run(client, "pipeline", [File("a.docx", OfficeFiles.Docx("Sales"))], ("steps", """[{"tool":"office-to-pdf"},{"tool":"page-numbers"}]"""));
        Answer second = await Run(client, "pipeline", [File("a.pdf", Pages(1))], ("steps", """[{"tool":"rotate"},{"tool":"office-to-pdf"}]"""));

        Assert.Equal(3, first.Pdf().Pages.Count);
        Assert.Equal(400, second.Status);
        Assert.Equal("Step 2 (Office to PDF) takes an Office file, so it can only be the first step.", second.Problem);
    }

    [ProgramsFact("soffice")]
    public async Task LibreOffice_converts_a_Word_file()
    {
        HttpClient client = new StudioFactory().CreateClient();

        Answer answer = await Run(client, "office-to-pdf", [File("report.docx", OfficeFiles.Docx("Quarterly sales went up"))]);

        Assert.Contains("Quarterly sales went up", Texts(answer.Pdf())[0], StringComparison.Ordinal);
    }

    [ProgramsFact("soffice")]
    public async Task LibreOffice_converts_a_CSV_file_split_by_semicolons()
    {
        HttpClient client = new StudioFactory().CreateClient();

        Answer answer = await Run(client, "office-to-pdf", [File("counts.csv", "Name;Count\nApples;12\n"u8.ToArray())]);

        string text = Texts(answer.Pdf())[0];
        Assert.Contains("Apples", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Apples;12", text, StringComparison.Ordinal);
    }

    [ProgramsFact("soffice")]
    public async Task LibreOffice_loads_no_picture_a_document_links_to_by_URL_or_by_path()
    {
        // A server that counts connections, and a picture on this machine's disk.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int connections = 0;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using TcpClient _ = await listener.AcceptTcpClientAsync();
                Interlocked.Increment(ref connections);
            }
        });
        string picture = Path.Combine(Path.GetTempPath(), $"studio-test-{Guid.NewGuid():N}.png");
        await System.IO.File.WriteAllBytesAsync(picture, Convert.FromBase64String(OnePixelPng));
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            byte[] odt = OfficeFiles.Odt("Linked pictures", $"http://127.0.0.1:{port}/picture.png", new Uri(picture).AbsoluteUri);
            HttpClient client = new StudioFactory().CreateClient();

            Answer answer = await Run(client, "office-to-pdf", [File("links.odt", odt)]);

            PdfDocument document = answer.Pdf();
            Assert.Contains("Linked pictures", Texts(document)[0], StringComparison.Ordinal);
            var images = new EditToolTests.ImageCounter();
            document.Pages[0].ReadContent(images);
            Assert.Equal(0, images.Count);
            Assert.Equal(0, connections);
        }
        finally
        {
            System.IO.File.Delete(picture);
            listener.Stop();
        }
    }
}

public sealed class ProgramRunnerTests
{
    private static (string Program, string[] Arguments) Waiting => OperatingSystem.IsWindows()
        ? (Programs.Locate("ping")!, ["-n", "30", "127.0.0.1"])
        : (Programs.Locate("sleep")!, ["30"]);

    [Fact]
    public void A_program_that_runs_too_long_is_stopped()
    {
        (string program, string[] arguments) = Waiting;
        using var folder = new Scratch();
        var programs = new Programs(null, null, null, new ProgramRunner(), TimeSpan.FromSeconds(1));
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var error = Assert.Throws<ToolException>(() => programs.Run(program, arguments, folder, CancellationToken.None));

        Assert.Contains("took longer than 1 seconds and was stopped", error.Message, StringComparison.Ordinal);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"Stopped after {clock.Elapsed}.");
    }

    [Fact]
    public void A_cancelled_request_stops_its_program()
    {
        (string program, string[] arguments) = Waiting;
        using var folder = new Scratch();
        var programs = new Programs(null, null, null, new ProgramRunner(), TimeSpan.FromSeconds(60));
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Assert.Throws<OperationCanceledException>(() => programs.Run(program, arguments, folder, cancel.Token));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"Stopped after {clock.Elapsed}.");
    }

    [Fact]
    public void A_program_sees_only_the_environment_it_is_given()
    {
        (string program, string[] arguments) = OperatingSystem.IsWindows()
            ? (Programs.Locate("cmd")!, new[] { "/c", "set" })
            : (Programs.Locate("env")!, []);
        using var folder = new Scratch();
        var programs = new Programs(null, null, null, new ProgramRunner(), TimeSpan.FromSeconds(30));
        Environment.SetEnvironmentVariable("STUDIO_TEST_SECRET", "s3cret");
        try
        {
            ProgramRun run = programs.Run(program, arguments, folder, CancellationToken.None, ("STUDIO_CHOSEN", "yes"));

            Assert.Equal(0, run.ExitCode);
            Assert.DoesNotContain("STUDIO_TEST_SECRET", run.Output, StringComparison.Ordinal);
            Assert.Contains("STUDIO_CHOSEN=yes", run.Output, StringComparison.Ordinal);
            Assert.Contains($"HOME={folder.Path}", run.Output, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("STUDIO_TEST_SECRET", null);
        }
    }

    [Fact]
    public void A_scratch_folder_is_private_and_gone_after_use()
    {
        string path;
        using (var folder = new Scratch())
        {
            path = folder.Path;
            System.IO.File.WriteAllText(folder.File("a.txt"), "x");
            Directory.CreateDirectory(folder.Folder("sub"));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, System.IO.File.GetUnixFileMode(path));
            }
        }

        Assert.False(Directory.Exists(path));
    }
}
