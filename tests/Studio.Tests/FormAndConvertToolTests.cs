using System.Text;
using PdfOmnibus.Forms;
using static PdfOmnibus.Studio.Tests.Studio;

namespace PdfOmnibus.Studio.Tests;

public sealed class FormAndConvertToolTests(StudioFactory factory) : IClassFixture<StudioFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static byte[] Form() => Pages(1, change: document =>
    {
        document.Form.AddTextField("name", document.Pages[0], x: 180, y: 600, width: 250, height: 20);
        document.Form.AddCheckBox("agree", document.Pages[0], x: 180, y: 570, size: 14);
    });

    [Fact]
    public async Task Form_fields_lists_names_and_kinds()
    {
        Answer answer = await Run(_client, "form-fields", [File("form.pdf", Form())]);

        var fields = answer.Json.GetProperty("fields").EnumerateArray().Select(f => (f.GetProperty("name").GetString(), f.GetProperty("type").GetString())).ToList();
        Assert.Equal([("name", "text"), ("agree", "checkbox")], fields);
    }

    [Fact]
    public async Task Fill_form_sets_values_by_name()
    {
        Answer answer = await Run(_client, "fill-form", [File("form.pdf", Form())], ("values", """{"name": "Ada Lovelace", "agree": true}"""));

        PdfDocument result = answer.Pdf();
        Assert.Equal("Ada Lovelace", ((PdfTextField)result.Form["name"]!).Value);
        Assert.True(((PdfCheckBox)result.Form["agree"]!).IsChecked);
    }

    [Fact]
    public async Task Fill_form_and_flatten_leaves_the_value_on_the_page()
    {
        Answer answer = await Run(_client, "fill-form", [File("form.pdf", Form())], ("values", """{"name": "Ada Lovelace"}"""), ("flatten", "true"));

        PdfDocument result = answer.Pdf();
        Assert.Empty(result.Form.Fields);
        Assert.Contains("Ada Lovelace", result.Pages[0].ExtractText());
    }

    [Fact]
    public async Task Fill_form_refuses_to_flatten_text_the_form_font_cannot_draw()
    {
        // The form's standard font has no Chinese characters: flattening would drop the value without a word.
        Answer answer = await Run(_client, "fill-form", [File("form.pdf", Form())], ("values", """{"name": "李雷", "agree": true}"""), ("flatten", "true"));

        Assert.Equal(400, answer.Status);
        Assert.Contains("\"name\"", answer.Problem);
        Assert.Contains("without flattening", answer.Problem);
    }

    [Fact]
    public async Task Fill_form_keeps_text_the_form_font_cannot_draw_and_names_the_field()
    {
        Answer answer = await Run(_client, "fill-form", [File("form.pdf", Form())], ("values", """{"name": "李雷", "agree": true}"""));

        Assert.Equal(200, answer.Status);
        Assert.Equal("李雷", ((PdfTextField)answer.Pdf().Form["name"]!).Value);
        Assert.True(answer.Pdf().Form.NeedAppearances);
        Assert.Equal(["name"], answer.Report!.Value.GetProperty("viewerDraws").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Fill_form_names_fields_that_do_not_exist()
    {
        Answer answer = await Run(_client, "fill-form", [File("form.pdf", Form())], ("values", """{"nmae": "Ada"}"""));

        Assert.Equal(400, answer.Status);
        Assert.Equal("The form has no field \"nmae\".", answer.Problem);
    }

    [Fact]
    public async Task Flatten_draws_the_fields_into_the_page()
    {
        Answer answer = await Run(_client, "flatten", [File("form.pdf", Form())]);

        Assert.Empty(answer.Pdf().Form.Fields);
        Assert.Equal(2, answer.Report!.Value.GetProperty("flattened").GetInt32());
    }

    [Fact]
    public async Task Pdf_to_text_ends_each_page_with_a_form_feed()
    {
        Answer answer = await Run(_client, "pdf-to-text", [File("a.pdf", Pages(2))]);

        Assert.Equal("text/plain", answer.ContentType);
        Assert.Equal(["Page 1", "Page 2", ""], answer.Text.Split('\f').Select(t => t.Trim()));
    }

    [Fact]
    public async Task Info_describes_pages_and_metadata()
    {
        Answer answer = await Run(_client, "info", [File("a.pdf", Pages(3))]);

        Assert.Equal(3, answer.Json.GetProperty("pageCount").GetInt32());
        Assert.Equal("Test file", answer.Json.GetProperty("title").GetString());
        Assert.Equal(595.28, answer.Json.GetProperty("pages")[0].GetProperty("width").GetDouble());
    }

    [Fact]
    public async Task Html_becomes_a_pdf()
    {
        const string html = "<!DOCTYPE html><html><head><style>@page { size: A5 } h1 { color: navy }</style></head><body><h1>Invoice 42</h1><p>Total: 10.00</p></body></html>";

        Answer answer = await Run(_client, "html-to-pdf", [File("invoice.html", Encoding.UTF8.GetBytes(html))]);

        PdfDocument result = answer.Pdf();
        Assert.Contains("Invoice 42", result.Pages[0].ExtractText());
        Assert.Equal(420, result.Pages[0].Width, 0);
    }

    [Fact]
    public async Task Html_page_size_option_overrides_the_css()
    {
        const string html = "<html><body><p>Hello</p></body></html>";

        Answer answer = await Run(_client, "html-to-pdf", [File("a.html", Encoding.UTF8.GetBytes(html))], ("pageSize", "letter"), ("landscape", "true"));

        Assert.Equal(792, answer.Pdf().Pages[0].Width, 0);
    }

    [Theory]
    [InlineData("<img src=\"/etc/hostname\">", "points outside the page")]
    [InlineData("<img src=\"file:///etc/hostname\">", "points outside the page")]
    [InlineData("<img src=\"logo.png\">", "points outside the page")]
    [InlineData("<svg><image href=\"/etc/hostname\"/></svg>", "points outside the page")]
    [InlineData("<svg><image xlink:href=\"/etc/hostname\"/></svg>", "points outside the page")]
    [InlineData("<link rel=\"stylesheet\" href=\"/etc/style.css\">", "<link> isn't allowed")]
    [InlineData("<base href=\"file:///etc/\">", "<base> isn't allowed")]
    [InlineData("<style>@font-face { font-family: x; src: url(/etc/hostname) }</style>", "outside the page")]
    [InlineData("<style>@import 'other.css';</style>", "outside the page")]
    [InlineData("<p style=\"background: URL( '/etc/hostname' )\">x</p>", "outside the page")]
    [InlineData("<style>p { background: \\75rl(/etc/hostname) }</style>", "CSS escapes")]
    public async Task Html_that_points_outside_itself_is_refused(string body, string problem)
    {
        Answer answer = await Run(_client, "html-to-pdf", [File("a.html", Encoding.UTF8.GetBytes($"<html><body>{body}<p>x</p></body></html>"))]);

        Assert.Equal(400, answer.Status);
        Assert.Contains(problem, answer.Problem);
    }

    [Fact]
    public async Task Html_may_carry_images_and_links_of_its_own()
    {
        // A 1x1 PNG.
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
        string html = $"<html><body><p><a href=\"https://example.com/\">Link</a> <a href=\"#top\">Top</a></p><img src=\"data:image/png;base64,{png}\" width=\"10\" height=\"10\"></body></html>";

        Answer answer = await Run(_client, "html-to-pdf", [File("a.html", Encoding.UTF8.GetBytes(html))]);

        Assert.Equal(200, answer.Status);
    }
}
