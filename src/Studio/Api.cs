using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;
using PdfOmnibus.Studio.Tools;

namespace PdfOmnibus.Studio;

/// <summary>
/// The REST API: GET /api/tools lists the tools; POST /api/tools/{id} runs one on multipart/form-data, with the input
/// files in "files" fields, options as fields of their own, and file options (such as a certificate) under their
/// option's name. The answer is the result file; a report, where a tool has one, is in the X-Tool-Report header as
/// base64 JSON. Problems come back as application/problem+json.
/// </summary>
internal static class Api
{
    public static readonly JsonSerializerOptions Json = CreateJson();

    public const string ReportHeader = "X-Tool-Report";

    public static void MapStudioApi(this WebApplication app)
    {
        RouteGroupBuilder api = app.MapGroup("/api");
        api.MapGet("/tools", (ToolCatalog catalog) => Results.Json(catalog.All.Select(t => t.Info), Json));
        api.MapGet("/health", () => Results.Json(new { status = "ok" }, Json));
        api.MapPost("/tools/{id}", Run).DisableAntiforgery().RequireRateLimiting(Limits.ToolPolicy);
    }

    public static ToolResult JsonResult(string fileName, object value) =>
        new(fileName, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(value, Json));

    private static async Task<IResult> Run(string id, HttpContext context, ToolCatalog catalog, StudioOptions limits, ILoggerFactory loggers)
    {
        IPdfTool? tool = catalog.Find(id);
        if (tool is null)
        {
            return Problem(StatusCodes.Status404NotFound, $"There is no tool \"{id}\". GET /api/tools lists them.");
        }

        if (tool.Info.Unavailable is { } why)
        {
            return Problem(StatusCodes.Status501NotImplemented, why);
        }

        HttpRequest request = context.Request;
        if (!request.HasFormContentType)
        {
            return Problem(StatusCodes.Status400BadRequest, "Send the files as multipart/form-data.");
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(context.RequestAborted);
        }
        catch (InvalidDataException error)
        {
            return Problem(StatusCodes.Status413PayloadTooLarge, $"The request is too large or malformed: {error.Message}");
        }
        catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Problem(StatusCodes.Status413PayloadTooLarge, $"The files are larger than this server takes ({limits.MaxUploadMegabytes} MB).");
        }

        var files = new List<InputFile>();
        var optionFiles = new Dictionary<string, List<InputFile>>(StringComparer.Ordinal);
        foreach (IFormFile file in form.Files)
        {
            using var buffer = new MemoryStream((int)Math.Min(file.Length, int.MaxValue));
            await file.CopyToAsync(buffer, context.RequestAborted);
            var input = new InputFile(string.IsNullOrWhiteSpace(file.FileName) ? "document" : Path.GetFileName(file.FileName), buffer.ToArray());
            if (file.Name == "files")
            {
                files.Add(input);
            }
            else if (optionFiles.TryGetValue(file.Name, out List<InputFile>? list))
            {
                list.Add(input);
            }
            else
            {
                optionFiles[file.Name] = [input];
            }
        }

        ToolInfo info = tool.Info;
        if (files.Count < info.MinFiles || files.Count > info.MaxFiles)
        {
            string wanted = info.MinFiles == info.MaxFiles ? $"{info.MinFiles}" : $"{info.MinFiles} to {info.MaxFiles}";
            return Problem(StatusCodes.Status400BadRequest, $"{info.Name} takes {wanted} file{(info.MaxFiles == 1 ? "" : "s")} in \"files\"; {files.Count} came.");
        }

        var values = form.ToDictionary(f => f.Key, f => f.Value.ToString(), StringComparer.Ordinal);
        var toolRequest = new ToolRequest(files, values, optionFiles, limits, context.RequestAborted);
        ILogger logger = loggers.CreateLogger("PdfOmnibus.Studio.Tools");
        try
        {
            ToolResult result = tool.Run(toolRequest);
            if (result.Report is not null)
            {
                context.Response.Headers[ReportHeader] = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(result.Report, Json));
            }

            return Results.File(result.Data, result.ContentType, result.FileName);
        }
        catch (ToolException error)
        {
            return Problem(StatusCodes.Status400BadRequest, error.Message);
        }
        catch (CryptographicException error)
        {
            return Problem(StatusCodes.Status400BadRequest, $"A cryptographic step failed: {error.Message}");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // A pipeline step names itself; the cause is what the tool ran into.
            (string who, Exception cause) = error is PipelineStepException step ? (step.Step, step.InnerException!) : (info.Name, error);

            // The message may quote the file; the log keeps only what failed, never content.
            logger.LogError("Tool {Tool} failed: {Who}: {Type}", id, who, cause.GetType().FullName);
            return Problem(StatusCodes.Status422UnprocessableEntity, $"{who} couldn't process this file ({cause.GetType().Name}: {Truncate(cause.Message)}).");
        }
    }

    private static IResult Problem(int status, string detail) => Results.Problem(detail: detail, statusCode: status);

    private static string Truncate(string text) => text.Length > 300 ? text[..300] + "…" : text;

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}

/// <summary>Request size and concurrency limits, from <see cref="StudioOptions"/>.</summary>
internal static class Limits
{
    public const string ToolPolicy = "tools";

    public static void AddStudioLimits(this WebApplicationBuilder builder, StudioOptions options)
    {
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Limits.MaxRequestBodySize = options.MaxRequestBytes;
            kestrel.AddServerHeader = false;
        });
        builder.Services.Configure<FormOptions>(form =>
        {
            form.MultipartBodyLengthLimit = options.MaxRequestBytes;

            // Uploads stay in memory up to the size limit: past the default of 64 KB, ASP.NET would write them to temporary
            // files, and Studio promises that files never touch the disk.
            form.MemoryBufferThreshold = (int)Math.Min(int.MaxValue, options.MaxRequestBytes);
            form.ValueLengthLimit = 8 * 1024 * 1024;
            form.ValueCountLimit = 200;
        });
        builder.Services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status503ServiceUnavailable;
            limiter.AddConcurrencyLimiter(ToolPolicy, concurrency =>
            {
                concurrency.PermitLimit = options.MaxConcurrentJobs;
                concurrency.QueueLimit = options.MaxQueuedJobs;
                concurrency.QueueProcessingOrder = System.Threading.RateLimiting.QueueProcessingOrder.OldestFirst;
            });
        });
    }
}

/// <summary>Headers that keep the page from being framed, sniffed or given scripts from elsewhere.</summary>
internal static class SecurityHeaders
{
    // PDF.js needs a worker and WebAssembly (for JPEG 2000 and JBIG2 images), and draws pages into blob: and data: images.
    private const string Policy =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; worker-src 'self' blob:; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' blob: data:; font-src 'self' blob: data:; connect-src 'self' blob: data:; object-src 'none'; " +
        "base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        IHeaderDictionary headers = context.Response.Headers;
        headers.ContentSecurityPolicy = Policy;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            headers.CacheControl = "no-store";
        }

        await next(context);
    });

    public static string Decode(string header) => Encoding.UTF8.GetString(Convert.FromBase64String(header));
}
