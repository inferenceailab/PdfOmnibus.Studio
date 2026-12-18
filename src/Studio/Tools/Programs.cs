using System.Diagnostics;
using System.Text;

namespace PdfOmnibus.Studio.Tools;

/// <summary>
/// The outside programs some tools need: LibreOffice for Office files, pdftoppm and Tesseract for OCR. The full Docker
/// image has them. Where one is missing, the tools that need it are listed as unavailable and say where to get it.
/// </summary>
internal sealed class Programs(string? soffice, string? pdftoppm, string? tesseract, IProgramRunner runner, TimeSpan timeout, IReadOnlyList<string>? ocrLanguages = null)
{
    /// <summary>The image that has every program.</summary>
    public const string FullImage = "ghcr.io/inferenceailab/pdfomnibus-studio:full";

    /// <summary>The full path of LibreOffice's soffice, or null when this server doesn't have it.</summary>
    public string? Soffice { get; } = soffice;

    /// <summary>The full path of Poppler's pdftoppm, or null.</summary>
    public string? Pdftoppm { get; } = pdftoppm;

    /// <summary>The full path of Tesseract, or null.</summary>
    public string? Tesseract { get; } = tesseract;

    public IProgramRunner Runner { get; } = runner;

    /// <summary>How long one run of a program may take.</summary>
    public TimeSpan Timeout { get; } = timeout;

    /// <summary>The languages Tesseract has, as its codes such as eng and deu, in its order; empty without Tesseract.</summary>
    public IReadOnlyList<string> OcrLanguages { get; } = ocrLanguages ?? [];

    /// <summary>Finds the programs the settings name, on the PATH or by full path, and the languages Tesseract has.</summary>
    public static Programs Find(StudioOptions options)
    {
        var runner = new ProgramRunner();
        var timeout = TimeSpan.FromSeconds(options.ProgramTimeoutSeconds);
        string? tesseract = Locate(options.Tesseract);
        IReadOnlyList<string> languages = [];
        if (tesseract is not null)
        {
            var probe = new Programs(null, null, tesseract, runner, TimeSpan.FromSeconds(30));
            using var folder = new Scratch();
            try
            {
                languages = ParseLanguages(probe.Run(tesseract, ["--list-langs"], folder, CancellationToken.None).Output);
            }
            catch (Exception error) when (error is ToolException or System.ComponentModel.Win32Exception or IOException)
            {
                // A Tesseract that doesn't answer has no languages, and OCR says so.
            }
        }

        return new(Locate(options.Soffice), Locate(options.Pdftoppm), tesseract, runner, timeout, languages);
    }

    /// <summary>
    /// The languages in what tesseract --list-langs prints: a heading line, then one code a line. "osd" (orientation
    /// and script detection) isn't a language one reads in.
    /// </summary>
    public static IReadOnlyList<string> ParseLanguages(string output) => output
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(line => !line.Contains(' ', StringComparison.Ordinal) && !line.EndsWith(':') && line != "osd" && line.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
        .ToList();

    /// <summary>Why a tool can't run here: the program it needs, and where to get it.</summary>
    public static string Missing(string program) =>
        $"This tool needs {program}, which this server doesn't have. The full Docker image has it: {FullImage}.";

    /// <summary>A program by full path, or by name on the PATH; null when it isn't there.</summary>
    public static string? Locate(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        if (Path.IsPathFullyQualified(name))
        {
            return File.Exists(name) ? name : null;
        }

        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".com", ""] : [""];
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string extension in extensions)
            {
                string candidate = Path.Combine(folder, name + extension);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Runs a program in the folder. It gets no environment of the server's beyond what finding programs and libraries
    /// takes, so settings such as keys never reach it; its home and temporary folder are the request's own folder.
    /// </summary>
    public ProgramRun Run(string program, IReadOnlyList<string> arguments, Scratch folder, CancellationToken cancellation, params (string Name, string Value)[] environment)
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in (string[])["PATH", "SystemRoot", "windir", "TESSDATA_PREFIX"])
        {
            if (Environment.GetEnvironmentVariable(name) is { } value)
            {
                variables[name] = value;
            }
        }

        variables["HOME"] = folder.Path;
        variables["TMPDIR"] = folder.Path;
        variables["TEMP"] = folder.Path;
        variables["TMP"] = folder.Path;
        variables["LANG"] = "C.UTF-8";
        foreach ((string name, string value) in environment)
        {
            variables[name] = value;
        }

        return Runner.Run(program, arguments, folder.Path, variables, Timeout, cancellation);
    }
}

/// <summary>What an outside program did: its exit code, and the end of what it wrote.</summary>
internal sealed record ProgramRun(int ExitCode, string Output, string Errors)
{
    /// <summary>The last line the program wrote about a problem, to quote in a message: from its errors, else its output.</summary>
    public string? LastError => Last(Errors) ?? Last(Output);

    private static string? Last(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is { Length: > 0 } lines
        ? lines[^1].Length > 200 ? lines[^1][..200] + "…" : lines[^1]
        : null;
}

/// <summary>Starts outside programs. The tests put one in that makes the files a program would.</summary>
internal interface IProgramRunner
{
    /// <summary>
    /// Runs the program with these arguments, never through a shell, in the folder and with exactly the environment
    /// given, and waits for it. Throws a <see cref="ToolException"/> when it runs longer than the timeout, and stops
    /// it when the request is cancelled.
    /// </summary>
    ProgramRun Run(string program, IReadOnlyList<string> arguments, string folder, IReadOnlyDictionary<string, string> environment, TimeSpan timeout, CancellationToken cancellation);
}

internal sealed class ProgramRunner : IProgramRunner
{
    // What a program writes is kept only to quote its last line in a message.
    private const int MaxKept = 64 * 1024;

    public ProgramRun Run(string program, IReadOnlyList<string> arguments, string folder, IReadOnlyDictionary<string, string> environment, TimeSpan timeout, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Clear();
        foreach ((string variable, string value) in environment)
        {
            start.Environment[variable] = value;
        }

        string name = Path.GetFileNameWithoutExtension(program);
        using Process process = Process.Start(start) ?? throw new ToolException($"{name} didn't start.");
        process.StandardInput.Close();
        Task<string> output = Keep(process.StandardOutput);
        Task<string> errors = Keep(process.StandardError);
        using (cancellation.Register(() => Stop(process)))
        {
            if (!process.WaitForExit(timeout))
            {
                Stop(process);
                process.WaitForExit();
                throw new ToolException($"{name} took longer than {timeout.TotalSeconds:0} seconds and was stopped. Try a smaller file, or fewer pages.");
            }

            // Waits for the output streams to close as well.
            process.WaitForExit();
        }

        cancellation.ThrowIfCancellationRequested();
        return new ProgramRun(process.ExitCode, output.Result, errors.Result);
    }

    private static async Task<string> Keep(StreamReader reader)
    {
        var kept = new StringBuilder();
        char[] buffer = new char[8192];
        int read;
        while ((read = await reader.ReadAsync(buffer)) > 0)
        {
            kept.Append(buffer, 0, read);
            if (kept.Length > MaxKept)
            {
                kept.Remove(0, kept.Length - MaxKept);
            }
        }

        return kept.ToString();
    }

    private static void Stop(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // It ended already.
        }
    }
}

/// <summary>
/// A private folder for one request's files, where outside programs read and write them; it is deleted with
/// everything in it when the request ends. Only the server's own user can open it.
/// </summary>
internal sealed class Scratch : IDisposable
{
    public Scratch()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "studio-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(Path);
        }
        else
        {
            Directory.CreateDirectory(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public string Path { get; }

    /// <summary>The full path of a file in the folder.</summary>
    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>Makes a folder in the folder and gives its full path.</summary>
    public string Folder(string name) => Directory.CreateDirectory(File(name)).FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A program may still hold a file on Windows; the system's temporary folder cleanup gets it.
        }
    }
}
