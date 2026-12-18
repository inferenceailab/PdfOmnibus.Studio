using PdfOmnibus.Security;
using static PdfOmnibus.Studio.Tests.Studio;

namespace PdfOmnibus.Studio.Tests;

public sealed class SecurityToolTests(StudioFactory factory) : IClassFixture<StudioFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Redacted_text_is_gone_from_the_file_and_the_report_says_so()
    {
        byte[] input = Pages(2, "Account holder: Ada Lovelace, London");

        Answer answer = await Run(_client, "redact", [File("letter.pdf", input)], ("terms", "ada lovelace"));

        PdfDocument result = answer.Pdf();
        string text = string.Join(" ", Texts(result));
        Assert.DoesNotContain("Lovelace", text);
        Assert.Contains("London", text);
        Assert.True(answer.Report!.Value.GetProperty("glyphsRemoved").GetInt32() > 0);
        Assert.Equal(0, answer.Report!.Value.GetProperty("stillFound").GetArrayLength());
        Assert.Null(result.Info.Title); // metadata removed by default
    }

    [Fact]
    public async Task Match_case_misses_text_in_another_case()
    {
        Answer answer = await Run(_client, "redact", [File("letter.pdf", Pages(1, "Ada Lovelace"))], ("terms", "ada lovelace"), ("matchCase", "true"));

        Assert.Contains("Ada Lovelace", string.Join(" ", Texts(answer.Pdf())));
        Assert.Equal(0, answer.Report!.Value.GetProperty("marked").GetInt32());
    }

    [Fact]
    public async Task Redact_cleans_up_even_when_no_term_is_found()
    {
        Answer answer = await Run(_client, "redact", [File("letter.pdf", Pages(1, "Ada Lovelace"))], ("terms", "Babbage"));

        Assert.Equal(0, answer.Report!.Value.GetProperty("marked").GetInt32());
        Assert.Null(answer.Pdf().Info.Title);
    }

    [Fact]
    public async Task A_drawn_area_removes_what_is_under_it()
    {
        // "Page 1" sits at x 72, y 760 in 14 pt Helvetica.
        Answer answer = await Run(_client, "redact", [File("a.pdf", Pages(2))], ("areas", """[{"page": 1, "x": 60, "y": 750, "width": 120, "height": 30}]"""));

        Assert.Equal(["", "Page 2"], Texts(answer.Pdf()));
    }

    [Fact]
    public async Task Redact_needs_something_to_remove()
    {
        Answer answer = await Run(_client, "redact", [File("a.pdf", Pages(1))]);

        Assert.Equal(400, answer.Status);
    }

    [Fact]
    public async Task Protect_then_unlock_round_trips()
    {
        Answer protectedFile = await Run(_client, "protect", [File("a.pdf", Pages(1))], ("userPassword", "open sesame"));
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(protectedFile.Data));
        Assert.Equal(["Page 1"], Texts(protectedFile.Pdf("open sesame")));

        Answer wrong = await Run(_client, "unlock", [File("a-protected.pdf", protectedFile.Data)], ("password", "guess"));
        Assert.Equal(400, wrong.Status);
        Assert.Contains("password doesn't open", wrong.Problem);

        Answer unlocked = await Run(_client, "unlock", [File("a-protected.pdf", protectedFile.Data)], ("password", "open sesame"));
        Assert.False(unlocked.Pdf().IsEncrypted);
    }

    [Fact]
    public async Task Protect_refuses_encryption_that_protects_nothing()
    {
        Answer answer = await Run(_client, "protect", [File("a.pdf", Pages(1))]);

        Assert.Equal(400, answer.Status);
    }

    [Fact]
    public async Task Protect_without_a_password_still_restricts_printing()
    {
        Answer answer = await Run(_client, "protect", [File("a.pdf", Pages(1))], ("allowPrint", "false"));

        Assert.True(answer.Pdf().IsEncrypted);
    }

    [Fact]
    public async Task An_encrypted_file_asks_to_be_unlocked_first()
    {
        Answer protectedFile = await Run(_client, "protect", [File("a.pdf", Pages(1))], ("userPassword", "pw"));

        Answer answer = await Run(_client, "rotate", [File("a.pdf", protectedFile.Data)]);

        Assert.Equal(400, answer.Status);
        Assert.Equal("a.pdf needs a password to open. Unlock it first.", answer.Problem);
    }

    [Fact]
    public async Task Unlock_says_when_a_file_is_not_encrypted()
    {
        Answer answer = await Run(_client, "unlock", [File("a.pdf", Pages(1))]);

        Assert.Equal(400, answer.Status);
        Assert.Contains("isn't encrypted", answer.Problem);
    }

    [Fact]
    public async Task A_signed_file_checks_out_as_intact()
    {
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(Pages(1)), "files", "contract.pdf" },
            { new ByteArrayContent(Certificate("cert secret")), "certificate", "me.pfx" },
            { new StringContent("cert secret"), "certificatePassword" },
            { new StringContent("Approved"), "reason" },
            { new StringContent("true"), "visible" },
        };
        Answer signed = await Send(_client, "sign", form);
        Assert.Equal(200, signed.Status);
        Assert.Equal("Studio Test Signer", signed.Report!.Value.GetProperty("signer").GetString());

        Answer check = await Run(_client, "verify-signatures", [File("contract-signed.pdf", signed.Data)]);

        Assert.Equal(200, check.Status);
        System.Text.Json.JsonElement signature = check.Json.GetProperty("signatures")[0];
        Assert.True(signature.GetProperty("intact").GetBoolean());
        Assert.True(signature.GetProperty("unchangedSinceSigning").GetBoolean());
        Assert.Equal("Studio Test Signer", signature.GetProperty("signer").GetString());
    }

    [Fact]
    public async Task A_wrong_certificate_password_is_a_clear_problem()
    {
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(Pages(1)), "files", "contract.pdf" },
            { new ByteArrayContent(Certificate("right")), "certificate", "me.pfx" },
            { new StringContent("wrong"), "certificatePassword" },
        };

        Answer answer = await Send(_client, "sign", form);

        Assert.Equal(400, answer.Status);
        Assert.Contains("certificate can't be opened", answer.Problem);
    }

    [Fact]
    public async Task Clean_up_removes_attachments_and_metadata()
    {
        byte[] input = Pages(1, change: d => d.Attachments.Add("data.csv", "a;b\n1;2\n"u8.ToArray(), "text/csv", "Figures"));

        Answer answer = await Run(_client, "sanitize", [File("a.pdf", input)]);

        PdfDocument result = answer.Pdf();
        Assert.Empty(result.Attachments);
        Assert.Null(result.Info.Title);
        Assert.Equal(1, answer.Report!.Value.GetProperty("attachmentsBefore").GetInt32());
    }
}
