namespace PdfOmnibus.Studio;

/// <summary>Limits that keep one request from taking the server down. Set them in the "Studio" configuration section,
/// or as environment variables such as Studio__MaxUploadMegabytes=200.</summary>
internal sealed class StudioOptions
{
    /// <summary>The largest request, all files together.</summary>
    public int MaxUploadMegabytes { get; set; } = 100;

    /// <summary>The most pages a file may have, and the most a tool may write.</summary>
    public int MaxPages { get; set; } = 5000;

    /// <summary>How many tools run at the same time; more requests wait in a queue.</summary>
    public int MaxConcurrentJobs { get; set; } = Math.Max(2, Environment.ProcessorCount);

    /// <summary>How many requests may wait; beyond that the API answers 503.</summary>
    public int MaxQueuedJobs { get; set; } = 50;

    public long MaxRequestBytes => MaxUploadMegabytes * 1024L * 1024L;
}
