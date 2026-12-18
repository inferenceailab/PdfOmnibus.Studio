using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PdfOmnibus.Fonts;
using PdfOmnibus.Studio.Tools;

namespace PdfOmnibus.Studio.Tests;

/// <summary>The app in memory, with limits a test can set.</summary>
public sealed class StudioFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings = new(StringComparer.Ordinal);
    private Programs? _programs;

    public StudioFactory With(string key, string value)
    {
        _settings[key] = value;
        return this;
    }

    /// <summary>Outside programs of the test's choosing, such as a <see cref="FakeRunner"/>.</summary>
    internal StudioFactory With(Programs programs)
    {
        _programs = programs;
        return this;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach ((string key, string? value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        if (_programs is { } programs)
        {
            builder.ConfigureTestServices(services => services.AddSingleton(programs));
        }
    }
}

/// <summary>A tool's answer: the status, the file and the report.</summary>
internal sealed record Answer(int Status, byte[] Data, string? ContentType, string? FileName, JsonElement? Report)
{
    public string Text => Encoding.UTF8.GetString(Data);

    public PdfDocument Pdf(string? password = null)
    {
        Assert.True(Status == 200, $"Expected 200, got {Status}: {Text}");
        return PdfDocument.Open(Data, password is null ? null : new PdfOpenOptions { Password = password });
    }

    public JsonElement Json => JsonDocument.Parse(Data).RootElement;

    /// <summary>The detail of a problem answer.</summary>
    public string Problem => Json.GetProperty("detail").GetString()!;
}

/// <summary>Builds requests and test files.</summary>
internal static class Studio
{
    public static async Task<Answer> Run(HttpClient client, string tool, IEnumerable<(string Name, byte[] Data)> files, params (string Name, string Value)[] options)
    {
        using var form = new MultipartFormDataContent();
        foreach ((string name, byte[] data) in files)
        {
            var content = new ByteArrayContent(data);
            content.Headers.ContentType = new MediaTypeHeaderValue(name.EndsWith(".html", StringComparison.Ordinal) ? "text/html" : name.EndsWith(".pdf", StringComparison.Ordinal) ? "application/pdf" : "application/octet-stream");
            form.Add(content, "files", name);
        }

        foreach ((string name, string value) in options)
        {
            form.Add(new StringContent(value), name);
        }

        return await Send(client, tool, form);
    }

    /// <summary>A tool run with files of its options as well, such as a watermark's image.</summary>
    public static Task<Answer> Run(HttpClient client, string tool, (string Name, byte[] Data) file, IEnumerable<(string Option, byte[] Data)> optionFiles, params (string Name, string Value)[] options) =>
        Run(client, tool, file, optionFiles.Select(f => (f.Option, f.Option + ".png", f.Data)), options);

    /// <summary>Sends a PDF and files in option fields, each under the name given; a field may come several times.</summary>
    public static async Task<Answer> Run(HttpClient client, string tool, (string Name, byte[] Data) file, IEnumerable<(string Option, string FileName, byte[] Data)> optionFiles, params (string Name, string Value)[] options)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(file.Data);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(content, "files", file.Name);
        foreach ((string option, string fileName, byte[] data) in optionFiles)
        {
            form.Add(new ByteArrayContent(data), option, fileName);
        }

        foreach ((string name, string value) in options)
        {
            form.Add(new StringContent(value), name);
        }

        return await Send(client, tool, form);
    }

    public static async Task<Answer> Send(HttpClient client, string tool, HttpContent content)
    {
        using HttpResponseMessage response = await client.PostAsync($"/api/tools/{tool}", content);
        byte[] data = await response.Content.ReadAsByteArrayAsync();
        JsonElement? report = response.Headers.TryGetValues(Api.ReportHeader, out IEnumerable<string>? values)
            ? JsonDocument.Parse(Convert.FromBase64String(values.Single())).RootElement
            : null;
        return new Answer((int)response.StatusCode, data, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentDisposition?.FileName?.Trim('"'), report);
    }

    public static (string, byte[]) File(string name, byte[] data) => (name, data);

    /// <summary>A test font with a few characters of several scripts: A, 李, 雷, Ж, א, ب, क and ก.</summary>
    public static string ScriptFont => Path.Combine(AppContext.BaseDirectory, "Fixtures", "PdfOmnibusTestScripts-Regular.ttf");

    /// <summary>A 1x1 PNG, in base64.</summary>
    public const string OnePixelPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    /// <summary>A PDF whose pages say "Page 1", "Page 2" and so on, perhaps with more text on the first page.</summary>
    public static byte[] Pages(int count, string? firstPageText = null, Action<PdfDocument>? change = null)
    {
        var document = new PdfDocument { Info = { Title = "Test file", Author = "Studio tests" } };
        for (int i = 1; i <= count; i++)
        {
            PdfPage page = document.AddPage(PageSize.A4);
            page.Content.BeginText().SetFont(StandardFont.Helvetica, 14).MoveTextPosition(72, 760).ShowText($"Page {i}").EndText();
            if (i == 1 && firstPageText is not null)
            {
                page.Content.BeginText().SetFont(StandardFont.Helvetica, 12).MoveTextPosition(72, 700).ShowText(firstPageText).EndText();
            }
        }

        change?.Invoke(document);
        using var stream = new MemoryStream();
        document.Save(stream);
        return stream.ToArray();
    }

    /// <summary>The text of each page, trimmed.</summary>
    public static List<string> Texts(PdfDocument document) => document.Pages.Select(p => p.ExtractText().Trim()).ToList();

    /// <summary>A self-signed certificate with its key, as a .pfx file.</summary>
    public static byte[] Certificate(string password)
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Studio Test Signer", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return certificate.Export(X509ContentType.Pfx, password);
    }
}

/// <summary>Files on the server an uploaded page might point at: an image and a stylesheet that makes pages A5.</summary>
public sealed class ServerFiles : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("studio-files-");

    public ServerFiles()
    {
        System.IO.File.WriteAllBytes(Path.Combine(_directory.FullName, "logo.png"), Convert.FromBase64String(Studio.OnePixelPng));
        System.IO.File.WriteAllText(Path.Combine(_directory.FullName, "page.css"), "@page { size: A5 }");
    }

    /// <summary>The folder as a file: URL, ending in a slash.</summary>
    public string Url => new Uri(_directory.FullName + Path.DirectorySeparatorChar).AbsoluteUri;

    public void Dispose() => _directory.Delete(recursive: true);
}
