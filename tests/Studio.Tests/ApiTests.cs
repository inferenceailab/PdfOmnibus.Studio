using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using PdfOmnibus.Studio.Tools;
using static PdfOmnibus.Studio.Tests.Studio;

namespace PdfOmnibus.Studio.Tests;

public sealed class ApiTests(StudioFactory factory) : IClassFixture<StudioFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public void Uploads_are_kept_in_memory_up_to_the_size_limit()
    {
        var form = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Http.Features.FormOptions>>().Value;
        var options = factory.Services.GetRequiredService<StudioOptions>();

        Assert.True(form.MemoryBufferThreshold >= options.MaxRequestBytes);
    }

    [Fact]
    public async Task The_tool_list_describes_every_tool()
    {
        string json = await _client.GetStringAsync("/api/tools");
        System.Text.Json.JsonElement tools = System.Text.Json.JsonDocument.Parse(json).RootElement;

        Assert.Equal(factory.Services.GetRequiredService<ToolCatalog>().All.Count, tools.GetArrayLength());
        System.Text.Json.JsonElement split = tools.EnumerateArray().Single(t => t.GetProperty("id").GetString() == "split");
        Assert.Equal("zip", split.GetProperty("output").GetString());
        Assert.Equal("choice", split.GetProperty("options")[0].GetProperty("kind").GetString());
        Assert.Equal("pdf", split.GetProperty("accepts").GetString());
    }

    [Fact]
    public async Task Answers_carry_security_headers()
    {
        using HttpResponseMessage response = await _client.GetAsync("/api/tools");

        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task An_unknown_tool_is_404()
    {
        Answer answer = await Run(_client, "teleport", [File("a.pdf", Pages(1))]);

        Assert.Equal(404, answer.Status);
    }

    [Fact]
    public async Task A_request_that_is_not_a_form_is_refused()
    {
        using HttpResponseMessage response = await _client.PostAsync("/api/tools/rotate", new StringContent("{}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_file_that_is_not_a_pdf_is_a_clear_problem()
    {
        Answer answer = await Run(_client, "rotate", [File("notes.pdf", "just some text"u8.ToArray())]);

        Assert.Equal(400, answer.Status);
        Assert.StartsWith("notes.pdf can't be read as a PDF", answer.Problem);
    }

    [Fact]
    public async Task A_bad_option_is_named()
    {
        Answer answer = await Run(_client, "split", [File("a.pdf", Pages(3))], ("every", "0"));

        Assert.Equal(400, answer.Status);
        Assert.Equal("\"every\" must be a whole number from 1 to 3.", answer.Problem);
    }

    [Fact]
    public async Task Bad_json_is_named()
    {
        Answer answer = await Run(_client, "organize", [File("a.pdf", Pages(3))], ("pages", "[{page: 1}"));

        Assert.Equal(400, answer.Status);
        Assert.StartsWith("\"pages\" isn't valid JSON", answer.Problem);
    }

    [Fact]
    public async Task Files_over_the_page_limit_are_refused()
    {
        using StudioFactory limited = new StudioFactory().With("Studio:MaxPages", "2");
        Answer answer = await Run(limited.CreateClient(), "rotate", [File("a.pdf", Pages(3))]);

        Assert.Equal(400, answer.Status);
        Assert.Equal("a.pdf has 3 pages; this server takes at most 2.", answer.Problem);
    }

    [Fact]
    public async Task Requests_over_the_size_limit_are_refused()
    {
        using StudioFactory limited = new StudioFactory().With("Studio:MaxUploadMegabytes", "1");
        Answer answer = await Run(limited.CreateClient(), "rotate", [File("big.pdf", new byte[2 * 1024 * 1024])]);

        Assert.Equal(413, answer.Status);
    }

    [Fact]
    public async Task Health_answers()
    {
        Assert.Contains("ok", await _client.GetStringAsync("/api/health"));
    }
}

public sealed class PageRangeTests
{
    [Theory]
    [InlineData("", new[] { 0, 1, 2, 3, 4 })]
    [InlineData("all", new[] { 0, 1, 2, 3, 4 })]
    [InlineData("1-3, 5", new[] { 0, 1, 2, 4 })]
    [InlineData("4-", new[] { 3, 4 })]
    [InlineData("-2", new[] { 0, 1 })]
    [InlineData("last", new[] { 4 })]
    [InlineData("3-1", new[] { 2, 1, 0 })]
    [InlineData("odd", new[] { 0, 2, 4 })]
    [InlineData("even", new[] { 1, 3 })]
    [InlineData("2, 2, 1-2", new[] { 1, 0 })]
    public void Lists_become_page_indices(string text, int[] expected)
    {
        Assert.Equal(expected, PageRanges.Parse(text, 5));
    }

    [Theory]
    [InlineData("0", "Page 0 doesn't exist: the file has 5 pages.")]
    [InlineData("6", "Page 6 doesn't exist: the file has 5 pages.")]
    [InlineData("two", "\"two\" isn't a page or a range of pages, such as 3 or 2-5.")]
    [InlineData(",", "Name at least one page.")]
    public void Mistakes_are_explained(string text, string message)
    {
        Assert.Equal(message, Assert.Throws<ToolException>(() => PageRanges.Parse(text, 5)).Message);
    }

    [Fact]
    public void Groups_keep_each_part()
    {
        Assert.Equal([[0, 1], [4]], PageRanges.Groups("1-2, 5", 5).Select(g => g.ToArray()));
    }
}
