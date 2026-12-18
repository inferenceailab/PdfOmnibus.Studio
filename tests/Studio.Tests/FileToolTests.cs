using System.IO.Compression;
using System.Text;
using PdfOmnibus.Studio.Tools;
using static PdfOmnibus.Studio.Tests.Studio;

namespace PdfOmnibus.Studio.Tests;

public sealed class FileToolTests(StudioFactory factory) : IClassFixture<StudioFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Metadata_changes_what_is_sent_removes_what_is_sent_empty_and_keeps_the_rest()
    {
        byte[] input = Pages(1, change: d => d.Info.Subject = "Old subject");

        Answer answer = await Run(_client, "metadata", [File("a.pdf", input)], ("title", "  Annual report 2026 "), ("subject", ""), ("keywords", "report, 2026"));

        DocumentInfo info = answer.Pdf().Info;
        Assert.Equal("Annual report 2026", info.Title);
        Assert.Null(info.Subject);
        Assert.Equal("report, 2026", info.Keywords);
        Assert.Equal("Studio tests", info.Author);
        Assert.NotNull(info.ModificationDate);
        Assert.Equal(["title", "subject", "keywords"], answer.Report!.Value.GetProperty("changed").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Metadata_keeps_any_script_and_reports_when_nothing_changed()
    {
        Answer first = await Run(_client, "metadata", [File("a.pdf", Pages(1))], ("author", "李雷 and Ода"));
        Assert.Equal("李雷 and Ода", first.Pdf().Info.Author);

        Answer again = await Run(_client, "metadata", [File("a.pdf", first.Data)], ("author", "李雷 and Ода"), ("title", "Test file"));
        Assert.Empty(again.Report!.Value.GetProperty("changed").EnumerateArray());
    }

    [Fact]
    public async Task Metadata_refuses_a_value_too_long()
    {
        Answer answer = await Run(_client, "metadata", [File("a.pdf", Pages(1))], ("title", new string('x', 2001)));

        Assert.Equal(400, answer.Status);
        Assert.Contains("at most 2000 characters", answer.Problem);
    }

    [Fact]
    public async Task Attach_adds_every_file_sent_with_its_type_and_the_description()
    {
        Answer answer = await Run(_client, "attach", File("a.pdf", Pages(1)),
            [("attachments", "data.csv", "a,b\n1,2\n"u8.ToArray()), ("attachments", "notes.txt", "Hello"u8.ToArray())],
            ("description", "Source data"));

        PdfDocument result = answer.Pdf();
        Assert.Equal(["data.csv", "notes.txt"], result.Attachments.Select(a => a.Name).Order());
        PdfAttachment csv = result.Attachments["data.csv"]!;
        Assert.Equal("a,b\n1,2\n", Encoding.UTF8.GetString(csv.GetData()));
        Assert.Equal("text/csv", csv.MimeType);
        Assert.Equal("Source data", csv.Description);
        Assert.Equal(2, answer.Report!.Value.GetProperty("attached").GetInt32());
    }

    [Fact]
    public async Task Attach_replaces_a_file_of_the_same_name()
    {
        byte[] input = Pages(1, change: d => d.Attachments.Add("notes.txt", "Old"u8.ToArray()));

        Answer answer = await Run(_client, "attach", File("a.pdf", input), [("attachments", "notes.txt", "New"u8.ToArray())]);

        PdfDocument result = answer.Pdf();
        Assert.Equal("New", Encoding.UTF8.GetString(result.Attachments.Single().GetData()));
        Assert.Equal(1, answer.Report!.Value.GetProperty("replaced").GetInt32());
    }

    [Fact]
    public async Task Attach_needs_a_file()
    {
        Answer answer = await Run(_client, "attach", [File("a.pdf", Pages(1))]);

        Assert.Equal(400, answer.Status);
        Assert.Contains("attach", answer.Problem, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Extract_attachments_gives_a_zip_with_safe_unique_names()
    {
        byte[] input = Pages(1, change: d =>
        {
            d.Attachments.Add("report.txt", "one"u8.ToArray());
            d.Attachments.Add("../../evil/report.txt", "two"u8.ToArray());
            d.Attachments.Add("C:\\temp\\a<b>.txt", "three"u8.ToArray());
        });

        Answer answer = await Run(_client, "extract-attachments", [File("a.pdf", input)]);

        Assert.Equal(200, answer.Status);
        Assert.Equal("application/zip", answer.ContentType);
        using var zip = new ZipArchive(new MemoryStream(answer.Data));
        Assert.Equal(["a_b_.txt", "report (2).txt", "report.txt"], zip.Entries.Select(e => e.FullName).Order());
        Assert.Equal(["one", "two"], new[] { "report.txt", "report (2).txt" }.Select(name => new StreamReader(zip.GetEntry(name)!.Open()).ReadToEnd()).Order());
    }

    [Fact]
    public async Task Extract_attachments_says_when_there_are_none()
    {
        Answer answer = await Run(_client, "extract-attachments", [File("a.pdf", Pages(1))]);

        Assert.Equal(400, answer.Status);
        Assert.EndsWith("has no attached files.", answer.Problem);
    }

    [Theory]
    [InlineData("..", "attachment-1")]
    [InlineData("a/b/", "b")]
    [InlineData(" name. ", "name")]
    [InlineData("tab\there.txt", "tab_here.txt")]
    public void Safe_names_have_no_folders_or_refused_characters(string name, string safe)
    {
        Assert.Equal(safe, ExtractAttachmentsTool.SafeName(name, 1));
    }

    [Fact]
    public async Task Metadata_options_say_which_field_of_the_info_tool_fills_them()
    {
        using HttpResponseMessage response = await _client.GetAsync("/api/tools");
        string json = await response.Content.ReadAsStringAsync();

        Assert.Contains("\"prefill\":\"title\"", json);
        Assert.Contains("\"multiple\":true", json);
    }
}
