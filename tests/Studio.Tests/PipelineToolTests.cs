using System.IO.Compression;
using System.Text.Json;
using PdfOmnibus.Reading;
using static PdfOmnibus.Studio.Tests.Studio;

namespace PdfOmnibus.Studio.Tests;

public sealed class PipelineToolTests(StudioFactory factory) : IClassFixture<StudioFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static string Steps(params object[] steps) => JsonSerializer.Serialize(steps);

    [Fact]
    public async Task Each_step_works_on_what_the_one_before_made()
    {
        string steps = Steps(
            new { tool = "watermark", options = new { text = "DRAFT" } },
            new { tool = "page-numbers", options = new { format = "Page {page} of {pages}", fontSize = 12 } },
            new { tool = "protect", options = new { userPassword = "secret", allowCopy = false } });

        Answer answer = await Run(_client, "pipeline", [File("report.pdf", Pages(2))], ("steps", steps));

        PdfDocument result = answer.Pdf("secret");
        string text = result.Pages[1].ExtractText();
        Assert.Contains("DRAFT", text);
        Assert.Contains("Page 2 of 2", text);
        Assert.Equal("report-protected.pdf", answer.FileName);
        Assert.Equal(["watermark", "page-numbers", "protect"], answer.Report!.Value.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("tool").GetString()));
        Assert.Equal(2, answer.Report!.Value.GetProperty("steps")[0].GetProperty("report").GetProperty("pages").GetInt32());
    }

    [Fact]
    public async Task Merge_can_start_a_pipeline_with_several_files()
    {
        string steps = Steps(new { tool = "merge" }, new { tool = "page-numbers" });

        Answer answer = await Run(_client, "pipeline", [File("a.pdf", Pages(1)), File("b.pdf", Pages(2))], ("steps", steps));

        PdfDocument result = answer.Pdf();
        Assert.Equal(3, result.Pages.Count);
        Assert.Contains("3", result.Pages[2].GetLetters().Where(l => l.Y < 100).Select(l => l.Text));
    }

    [Fact]
    public async Task A_tool_that_gives_a_zip_file_can_end_a_pipeline()
    {
        string steps = Steps(new { tool = "page-numbers" }, new { tool = "split", options = new { mode = "every", every = 1 } });

        Answer answer = await Run(_client, "pipeline", [File("a.pdf", Pages(3))], ("steps", steps));

        Assert.Equal(200, answer.Status);
        Assert.Equal("application/zip", answer.ContentType);
        using var zip = new ZipArchive(new MemoryStream(answer.Data));
        Assert.Equal(3, zip.Entries.Count);
    }

    [Theory]
    [InlineData("""[{"tool":"split"},{"tool":"rotate"}]""", "Step 1 (Split) gives a ZIP file, not a PDF, so it can only be the last step.")]
    [InlineData("""[{"tool":"rotate"},{"tool":"merge"}]""", "Step 2 (Merge) takes several files, so it can only be the first step.")]
    [InlineData("""[{"tool":"rotate"},{"tool":"html-to-pdf"}]""", "Step 2 (HTML to PDF) takes an HTML file, so it can only be the first step.")]
    [InlineData("""[{"tool":"merge"}]""", "Step 1 (Merge) takes 2 to 50 files; 1 came.")]
    [InlineData("""[{"tool":"nothing"}]""", "Step 1: there is no tool \"nothing\". GET /api/tools lists them.")]
    [InlineData("""[{"tool":"pipeline","options":{"steps":"[]"}}]""", "Step 1: there is no tool \"pipeline\". GET /api/tools lists them.")]
    [InlineData("""[]""", "Add at least one step.")]
    public async Task Steps_that_cant_follow_each_other_are_refused_before_any_runs(string steps, string problem)
    {
        Answer answer = await Run(_client, "pipeline", [File("a.pdf", Pages(1))], ("steps", steps));

        Assert.Equal(400, answer.Status);
        Assert.Equal(problem, answer.Problem);
    }

    [Fact]
    public async Task A_pipeline_has_at_most_ten_steps()
    {
        string steps = Steps([.. Enumerable.Repeat(new { tool = "rotate" }, 11)]);

        Answer answer = await Run(_client, "pipeline", [File("a.pdf", Pages(1))], ("steps", steps));

        Assert.Equal(400, answer.Status);
        Assert.Contains("at most 10 steps", answer.Problem);
    }

    [Fact]
    public async Task A_step_says_which_step_it_is_when_it_refuses()
    {
        string steps = Steps(new { tool = "rotate" }, new { tool = "stamp", options = new { kind = "image" } });

        Answer answer = await Run(_client, "pipeline", [File("a.pdf", Pages(1))], ("steps", steps));

        Assert.Equal(400, answer.Status);
        Assert.StartsWith("Step 2 (Stamp): ", answer.Problem);
    }

    [Fact]
    public async Task A_step_gets_the_files_sent_for_it()
    {
        string steps = Steps(new { tool = "rotate" }, new { tool = "stamp", options = new { kind = "image" } });

        Answer answer = await Run(_client, "pipeline", File("a.pdf", Pages(1)), [("step2.image", "logo.png", Convert.FromBase64String(OnePixelPng))], ("steps", steps));

        var images = new EditToolTests.ImageCounter();
        answer.Pdf().Pages[0].ReadContent(images);
        Assert.Equal(1, images.Count);
    }

    [Fact]
    public async Task A_step_given_a_bad_value_names_the_step()
    {
        string steps = Steps(new { tool = "page-numbers", options = new { fontSize = "huge" } });

        Answer answer = await Run(_client, "pipeline", [File("a.pdf", Pages(1))], ("steps", steps));

        Assert.Equal(400, answer.Status);
        Assert.StartsWith("Step 1 (Page numbers): ", answer.Problem);
    }

    [Fact]
    public async Task Steps_must_be_json()
    {
        Answer answer = await Run(_client, "pipeline", [File("a.pdf", Pages(1))], ("steps", "watermark then stamp"));

        Assert.Equal(400, answer.Status);
        Assert.StartsWith("\"steps\" isn't valid JSON", answer.Problem);
    }
}
