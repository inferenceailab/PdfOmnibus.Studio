using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using PdfOmnibus.Annotations;
using PdfOmnibus.Security;
using PdfOmnibus.Signatures;

namespace PdfOmnibus.Studio.Tools;

/// <summary>An area to black out, in PDF points from the page's bottom-left corner, as the redaction screen draws it.</summary>
internal sealed record RedactionArea(int Page, double X, double Y, double Width, double Height);

/// <summary>Marks text and areas, applies the marks so what they cover leaves the file, and then checks the saved
/// file for the text again.</summary>
internal sealed partial class RedactTool : IPdfTool
{
    public ToolInfo Info { get; } = new("redact", "Redact", Categories.Security, "Remove text and areas for good: what is redacted leaves the file, it isn't just covered.")
    {
        Screen = "redact",
        Options =
        [
            new("terms", "Text to remove", OptionKind.LongText) { Help = "One word or phrase per line, removed wherever a page shows it." },
            new("matchCase", "Match case", OptionKind.Boolean) { Default = "false" },
            new("wholeLines", "Remove whole lines", OptionKind.Boolean)
            {
                Default = "false",
                Help = "A blacked-out word keeps its width, which can give a short name away. This removes the lines it's on.",
            },
            new("areas", "Areas", OptionKind.Json)
            {
                Widget = "redaction-areas",
                Help = "Drawn on the pages, or as [{\"page\": 1, \"x\": 72, \"y\": 600, \"width\": 150, \"height\": 50}] in the page's coordinates: points, y going up.",
            },
            new("overlayText", "Text on the black boxes", OptionKind.Text) { Help = "Such as \"Withheld\". Empty for none." },
            new("removeMetadata", "Remove the document's metadata", OptionKind.Boolean) { Default = "true", Help = "Title, author and the like, where the text may also be." },
            new("removeAttachments", "Remove attached files", OptionKind.Boolean) { Default = "false" },
            new("removeJavaScript", "Remove JavaScript", OptionKind.Boolean) { Default = "true" },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        StringComparison comparison = request.Flag("matchCase") ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var options = new RedactionOptions
        {
            OverlayText = request.Text("overlayText"),
            WholeLines = request.Flag("wholeLines"),
        };

        List<string> terms = (request.Text("terms") ?? "").Split('\n').Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().ToList();
        IReadOnlyList<RedactionArea> areas = request.Text("areas") is null ? [] : request.Json<List<RedactionArea>>("areas");
        if (terms.Count == 0 && areas.Count == 0)
        {
            throw new ToolException("Give text to remove or draw an area.");
        }

        int marked = 0;
        foreach (PdfPage page in document.Pages)
        {
            foreach (string term in terms)
            {
                marked += page.MarkForRedaction(term, options, comparison).Count;
            }
        }

        foreach (RedactionArea area in areas)
        {
            if (area.Page < 1 || area.Page > document.Pages.Count)
            {
                throw new ToolException($"Page {area.Page} doesn't exist: the file has {document.Pages.Count} pages.");
            }

            if (area.Width <= 0 || area.Height <= 0)
            {
                throw new ToolException($"An area on page {area.Page} has no size.");
            }

            document.Pages[area.Page - 1].AddRedaction(area.X, area.Y, area.Width, area.Height, options);
            marked++;
        }

        if (marked == 0)
        {
            Cleanup.MarkNothing(document);
        }

        RedactionReport report = document.ApplyRedactions(new RedactionCleanup
        {
            RemoveMetadata = request.Flag("removeMetadata", true),
            RemoveAttachments = request.Flag("removeAttachments"),
            RemoveJavaScript = request.Flag("removeJavaScript", true),
        });
        byte[] data = Pdf.Save(document);

        // The proof: open what will be sent back and look for every term in its text.
        PdfDocument saved = PdfDocument.Open(data);
        string text = Spaces(string.Join(" ", saved.Pages.Select(p => p.ExtractText())));
        List<string> stillFound = terms.Where(term => text.Contains(Spaces(term), comparison)).ToList();

        return new ToolResult(Pdf.Named(request.File, "redacted"), Pdf.ContentType, data)
        {
            Report = new
            {
                marked,
                report.Applied,
                report.GlyphsRemoved,
                report.PathsCut,
                images = report.ImagesCleared + report.ImagesRemoved,
                report.AnnotationsRemoved,
                report.FieldsRemoved,
                warnings = report.Warnings.Take(20).Select(w => w.Length > 300 ? w[..300] + "…" : w).ToList(),
                stillFound,
            },
        };
    }

    private static string Spaces(string text) => Whitespace().Replace(text, " ");

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

/// <summary>Encrypts with AES-256: a password to open the file, and what may be done with it.</summary>
internal sealed class ProtectTool : IPdfTool
{
    public ToolInfo Info { get; } = new("protect", "Add a password", Categories.Security, "Encrypt a PDF: a password to open it, and what readers may do with it.")
    {
        Options =
        [
            new("userPassword", "Password to open", OptionKind.Password) { Help = "Empty: the file opens without one, but the permissions below still apply." },
            new("ownerPassword", "Owner password", OptionKind.Password) { Help = "Lifts the restrictions. Empty: a random one nobody knows." },
            new("allowPrint", "Allow printing", OptionKind.Boolean) { Default = "true" },
            new("allowCopy", "Allow copying text and images", OptionKind.Boolean) { Default = "true" },
            new("allowModify", "Allow changes", OptionKind.Boolean) { Default = "true" },
            new("allowAnnotate", "Allow comments", OptionKind.Boolean) { Default = "true" },
            new("allowFillForms", "Allow filling in forms", OptionKind.Boolean) { Default = "true" },
            new("allowAssemble", "Allow adding, removing and rotating pages", OptionKind.Boolean) { Default = "true" },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        PdfPermissions permissions = PdfPermissions.ExtractForAccessibility;
        permissions |= request.Flag("allowPrint", true) ? PdfPermissions.Print | PdfPermissions.PrintHighQuality : 0;
        permissions |= request.Flag("allowCopy", true) ? PdfPermissions.CopyContent : 0;
        permissions |= request.Flag("allowModify", true) ? PdfPermissions.Modify : 0;
        permissions |= request.Flag("allowAnnotate", true) ? PdfPermissions.Annotate : 0;
        permissions |= request.Flag("allowFillForms", true) ? PdfPermissions.FillForms : 0;
        permissions |= request.Flag("allowAssemble", true) ? PdfPermissions.Assemble : 0;

        string user = request.Text("userPassword") ?? "";
        if (user.Length == 0 && permissions == PdfPermissions.All)
        {
            throw new ToolException("Set a password to open the file, or take away a permission: otherwise the encryption protects nothing.");
        }

        string owner = request.Text("ownerPassword") ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        if (owner == user && user.Length > 0)
        {
            throw new ToolException("The owner password must differ from the password to open: otherwise everyone who opens the file can lift the restrictions.");
        }

        document.Encryption = new PdfEncryption(user, owner, permissions);
        return Pdf.Result(Pdf.Named(request.File, "protected"), document);
    }
}

/// <summary>Saves an encrypted file without encryption.</summary>
internal sealed class UnlockTool : IPdfTool
{
    public ToolInfo Info { get; } = new("unlock", "Remove a password", Categories.Security, "Save an encrypted PDF without its password and restrictions.")
    {
        Options = [new("password", "Password", OptionKind.Password) { Help = "Empty if the file opens without one." }],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File, request.Text("password"));
        if (!document.IsEncrypted)
        {
            throw new ToolException($"{request.File.Name} isn't encrypted.");
        }

        return Pdf.Result(Pdf.Named(request.File, "unlocked"), document);
    }
}

/// <summary>Signs with a certificate and its private key from a .pfx or .p12 file.</summary>
internal sealed class SignTool : IPdfTool
{
    public ToolInfo Info { get; } = new("sign", "Sign with a certificate", Categories.Security, "Add a digital signature that shows who signed and that nothing changed since.")
    {
        Options =
        [
            new("certificate", "Certificate (.pfx or .p12)", OptionKind.File)
            {
                Required = true,
                Accept = ".pfx,.p12",
                Help = "With its private key. It's used for this signature only and not kept.",
            },
            new("certificatePassword", "Certificate password", OptionKind.Password),
            new("reason", "Reason", OptionKind.Text) { Help = "Such as \"Approved\"." },
            new("location", "Location", OptionKind.Text),
            new("visible", "Show the signature on the last page", OptionKind.Boolean) { Default = "false" },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        InputFile certificateFile = request.OptionFile("certificate") ?? throw new ToolException("Send the certificate as a .pfx or .p12 file.");
        X509Certificate2Collection certificates;
        try
        {
            certificates = X509CertificateLoader.LoadPkcs12Collection(certificateFile.Data, request.Text("certificatePassword"), X509KeyStorageFlags.EphemeralKeySet);
        }
        catch (CryptographicException)
        {
            throw new ToolException("The certificate can't be opened: check its password, and that it's a .pfx or .p12 file.");
        }

        try
        {
            X509Certificate2 certificate = certificates.FirstOrDefault(c => c.HasPrivateKey)
                ?? throw new ToolException("The certificate file has no private key, so it can't sign.");
            PdfPage last = document.Pages[^1];
            var options = new PdfSignatureOptions
            {
                Reason = request.Text("reason"),
                Location = request.Text("location"),
                Page = request.Flag("visible") ? last : null,
                X = last.Left + 36,
                Y = last.Bottom + 36,
            };

            using var output = new MemoryStream();
            document.Sign(output, new CertificateSigner(certificate, certificates.Where(c => c != certificate)), options);
            return new ToolResult(Pdf.Named(request.File, "signed"), Pdf.ContentType, output.ToArray())
            {
                Report = new { signer = certificate.GetNameInfo(X509NameType.SimpleName, false), validUntil = certificate.NotAfter },
            };
        }
        finally
        {
            foreach (X509Certificate2 certificate in certificates)
            {
                certificate.Dispose();
            }
        }
    }
}

/// <summary>Checks every signature: intact, what it covers, what changed after, and whether its chain is trusted.</summary>
internal sealed class VerifySignaturesTool : IPdfTool
{
    public ToolInfo Info { get; } = new("verify-signatures", "Check signatures", Categories.Security, "See who signed a PDF, whether the signatures are intact, and what changed after signing.")
    {
        Output = "json",
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        var signatures = document.VerifySignatures().Select(s => new
        {
            field = s.FieldName,
            signer = s.Signer?.GetNameInfo(X509NameType.SimpleName, false),
            issuer = s.Signer?.GetNameInfo(X509NameType.SimpleName, true),
            validFrom = s.Signer?.NotBefore,
            validTo = s.Signer?.NotAfter,
            signedAt = s.ClaimedSigningTime,
            timestamp = s.Timestamp is { } t ? new { t.Time, t.Verified } : null,
            intact = s.DigestMatches && s.SignatureVerifies,
            unchangedSinceSigning = s.IntactAndUnchangedSinceSigning,
            coverage = s.Coverage.ToString(),
            changesAfterSigning = s.ChangesAfterSigning.SelectMany(c => c.Kinds).Distinct().Select(k => k.ToString()).ToList(),
            trusted = s.Chain?.Trusted,
            problems = s.Problems,
        }).ToList();

        return Api.JsonResult(Pdf.Named(request.File, "signatures", ".json"), new { signatures });
    }
}

/// <summary>Removes what a file carries besides its pages: JavaScript, attached files, metadata.</summary>
internal sealed class SanitizeTool : IPdfTool
{
    public ToolInfo Info { get; } = new("sanitize", "Clean up", Categories.Security, "Remove JavaScript, attached files and metadata before you share a PDF.")
    {
        Options =
        [
            new("removeJavaScript", "Remove JavaScript", OptionKind.Boolean) { Default = "true" },
            new("removeAttachments", "Remove attached files", OptionKind.Boolean) { Default = "true" },
            new("removeMetadata", "Remove metadata", OptionKind.Boolean) { Default = "true", Help = "Title, author, dates and the XMP metadata." },
        ],
    };

    public ToolResult Run(ToolRequest request)
    {
        PdfDocument document = request.Open(request.File);
        int attachments = document.Attachments.Count;
        Cleanup.MarkNothing(document);
        document.ApplyRedactions(new RedactionCleanup
        {
            RemoveJavaScript = request.Flag("removeJavaScript", true),
            RemoveAttachments = request.Flag("removeAttachments", true),
            RemoveMetadata = request.Flag("removeMetadata", true),
        });
        return Pdf.Result(Pdf.Named(request.File, "clean"), document, new { attachmentsBefore = attachments, attachmentsAfter = document.Attachments.Count });
    }
}

/// <summary>
/// PdfOmnibus 2.0 cleans a document (<see cref="RedactionCleanup"/>) only when a redaction was applied. A mark that
/// covers nothing, one point square outside the first page and without a fill, lets the cleanup run on its own.
/// </summary>
internal static class Cleanup
{
    public static void MarkNothing(PdfDocument document)
    {
        PdfPage page = document.Pages[0];
        page.AddRedaction(page.Left - 2, page.Bottom - 2, 1, 1, new RedactionOptions { Fill = null });
    }
}

internal static class Texts
{
    public static string Utf8(byte[] data) => new UTF8Encoding(false).GetString(data).TrimStart('\uFEFF');
}
