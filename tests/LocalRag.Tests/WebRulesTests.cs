using System.Net;
using System.Text;
using LocalRag.Core.Ollama;
using LocalRag.Core.Web;

namespace LocalRag.Tests;

public class UploadValidatorTests
{
    private static readonly byte[] Text = Encoding.UTF8.GetBytes("# Title\n\nSome text.");
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00];

    [Theory]
    [InlineData("notes.md")]
    [InlineData("notes.txt")]
    [InlineData("Handbook v2.MD")]
    [InlineData("remote-work_2025.txt")]
    public void Good_text_files_are_accepted(string name)
    {
        Assert.True(UploadValidator.Check(name, 100, Text).Ok);
    }

    [Fact]
    public void A_real_looking_docx_is_accepted()
    {
        Assert.True(UploadValidator.Check("policy.docx", 5000, Zip).Ok);
    }

    [Theory]
    [InlineData("../evil.md")]
    [InlineData("..\\evil.md")]
    [InlineData("sub/evil.md")]
    [InlineData("sub\\evil.md")]
    [InlineData("a..b.md")]
    [InlineData("C:evil.md")]
    [InlineData("a*b.md")]
    [InlineData("a?b.md")]
    [InlineData("a|b.md")]
    [InlineData("a\"b.md")]
    [InlineData("a<b>.md")]
    public void Names_that_could_leave_the_folder_or_break_it_are_rejected(string name)
    {
        var check = UploadValidator.Check(name, 100, Text);

        Assert.False(check.Ok);
        Assert.NotNull(check.Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".hidden.md")]
    [InlineData("~$lock.docx")]
    [InlineData(".md")]
    [InlineData("name.md.")]
    [InlineData("name.md ")]
    [InlineData(" name.md")]
    public void Empty_hidden_and_oddly_ending_names_are_rejected(string? name)
    {
        Assert.False(UploadValidator.Check(name, 100, Text).Ok);
    }

    [Fact]
    public void A_name_with_a_control_character_is_rejected()
    {
        Assert.False(UploadValidator.Check("a\nb.md", 100, Text).Ok);
        Assert.False(UploadValidator.Check("a\0b.md", 100, Text).Ok);
    }

    [Fact]
    public void A_name_of_exactly_the_longest_size_is_accepted_and_one_more_is_not()
    {
        var longest = new string('a', UploadValidator.MaxNameLength - 3) + ".md";
        Assert.Equal(UploadValidator.MaxNameLength, longest.Length);

        Assert.True(UploadValidator.Check(longest, 100, Text).Ok);
        Assert.False(UploadValidator.Check("a" + longest, 100, Text).Ok);
    }

    [Theory]
    [InlineData("a.exe")]
    [InlineData("a.pdf")]
    [InlineData("a.html")]
    [InlineData("a.md.exe")]
    [InlineData("noextension")]
    public void Other_file_types_are_rejected(string name)
    {
        var check = UploadValidator.Check(name, 100, Text);

        Assert.False(check.Ok);
        Assert.Contains(".md", check.Error);
    }

    [Fact]
    public void Size_limit_is_inclusive_and_empty_files_are_rejected()
    {
        Assert.True(UploadValidator.Check("a.md", UploadValidator.MaxBytes, Text).Ok);
        Assert.False(UploadValidator.Check("a.md", UploadValidator.MaxBytes + 1, Text).Ok);
        Assert.False(UploadValidator.Check("a.md", 0, []).Ok);
    }

    [Fact]
    public void A_docx_that_is_not_a_zip_is_rejected()
    {
        var check = UploadValidator.Check("a.docx", 100, Text);

        Assert.False(check.Ok);
        Assert.Contains("zip", check.Error);
    }

    [Fact]
    public void A_text_file_with_binary_bytes_is_rejected()
    {
        Assert.False(UploadValidator.Check("a.txt", 100, [0x41, 0x00, 0x42]).Ok);
    }

    [Fact]
    public void Bytes_that_are_not_UTF8_are_rejected_even_without_a_zero_byte()
    {
        Assert.False(UploadValidator.Check("a.txt", 100, [0xFF, 0xFE, 0x41, 0x42]).Ok);
        Assert.False(UploadValidator.Check("a.md", 100, [0x41, 0xC3, 0x28]).Ok);
    }

    [Fact]
    public void Normal_UTF8_text_with_accents_and_other_scripts_is_accepted()
    {
        var text = Encoding.UTF8.GetBytes("Caf\u00e9 \u00fc \u65e5\u672c\u8a9e \u0ba4\u0bae\u0bbf\u0bb4\u0bcd");

        Assert.True(UploadValidator.Check("a.txt", text.Length, text).Ok);
    }

    [Fact]
    public void A_UTF8_character_cut_off_at_the_end_is_fine_only_if_more_of_the_file_follows()
    {
        byte[] cutOff = [0x41, 0xE2, 0x82]; // the start of a euro sign

        Assert.True(UploadValidator.Check("a.txt", 5000, cutOff).Ok);
        Assert.False(UploadValidator.Check("a.txt", cutOff.Length, cutOff).Ok);
    }

    [Fact]
    public void A_zip_is_not_accepted_as_a_text_file()
    {
        // Real zip files always contain zero bytes, so a zip renamed to .md is caught by the binary check.
        Assert.False(UploadValidator.Check("a.md", 100, [0x50, 0x4B, 0x03, 0x04, 0x00, 0x00]).Ok);
    }

    [Fact]
    public void The_extension_check_ignores_case()
    {
        Assert.True(UploadValidator.Check("A.DOCX", 100, Zip).Ok);
    }
}

public class OriginCheckTests
{
    [Theory]
    [InlineData(null, "localhost:5058")]
    [InlineData("", "localhost:5058")]
    [InlineData("http://localhost:5058", "localhost:5058")]
    [InlineData("HTTP://LOCALHOST:5058", "localhost:5058")]
    [InlineData("https://example.com", "example.com")]
    [InlineData("https://example.com:443", "example.com")]
    public void No_origin_or_the_same_site_is_allowed(string? origin, string host)
    {
        Assert.True(OriginCheck.IsAllowed(origin, host));
    }

    [Theory]
    [InlineData("http://evil.example", "localhost:5058")]
    [InlineData("http://localhost:9999", "localhost:5058")]
    [InlineData("http://localhost", "localhost:5058")]
    [InlineData("http://localhost:5058.evil.example", "localhost:5058")]
    [InlineData("null", "localhost:5058")]
    [InlineData("file:///tmp/x.html", "localhost:5058")]
    [InlineData("not a url", "localhost:5058")]
    public void Another_site_or_a_strange_origin_is_refused(string origin, string host)
    {
        Assert.False(OriginCheck.IsAllowed(origin, host));
    }
}

public class OllamaHealthTests
{
    private static HttpClient Client(Func<HttpRequestMessage, string?, HttpResponseMessage> respond) =>
        new(new FakeHttpHandler(respond)) { BaseAddress = new Uri("http://localhost:11434") };

    private static HttpResponseMessage Models(params string[] names) =>
        FakeHttpHandler.Json("{\"models\":[" + string.Join(",", names.Select(n => $"{{\"name\":\"{n}\"}}")) + "]}");

    [Fact]
    public async Task Both_models_present_is_ok()
    {
        using var http = Client((_, _) => Models("llama3.2:3b", "nomic-embed-text:latest"));

        var health = await OllamaHealth.CheckAsync(http, new OllamaOptions());

        Assert.True(health.Ok);
        Assert.Equal("ready", health.Message);
    }

    [Fact]
    public async Task A_missing_model_is_named_with_the_command_to_get_it()
    {
        using var http = Client((_, _) => Models("llama3.2:3b"));

        var health = await OllamaHealth.CheckAsync(http, new OllamaOptions());

        Assert.True(health.Reachable);
        Assert.False(health.Ok);
        Assert.Equal(["nomic-embed-text"], health.MissingModels);
        Assert.Contains("ollama pull nomic-embed-text", health.Message);
    }

    [Fact]
    public async Task A_model_with_another_tag_does_not_count()
    {
        using var http = Client((_, _) => Models("llama3.2:1b", "nomic-embed-text"));

        var health = await OllamaHealth.CheckAsync(http, new OllamaOptions());

        Assert.Equal(["llama3.2:3b"], health.MissingModels);
    }

    [Fact]
    public async Task Ollama_not_running_is_reported_and_does_not_throw()
    {
        using var http = Client((_, _) => throw new HttpRequestException("refused"));

        var health = await OllamaHealth.CheckAsync(http, new OllamaOptions());

        Assert.False(health.Reachable);
        Assert.Contains("Is the Ollama app running?", health.Message);
    }

    [Fact]
    public async Task An_error_status_or_a_strange_reply_is_not_ok()
    {
        using var failing = Client((_, _) => FakeHttpHandler.Json("{}", HttpStatusCode.InternalServerError));
        using var strange = Client((_, _) => FakeHttpHandler.Json("{\"hello\":1}"));

        Assert.False((await OllamaHealth.CheckAsync(failing, new OllamaOptions())).Ok);
        Assert.False((await OllamaHealth.CheckAsync(strange, new OllamaOptions())).Ok);
    }

    // Never answers, but stops when it is cancelled, like a real connection.
    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }

    [Fact]
    public async Task A_cancel_by_the_caller_is_not_hidden()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var http = new HttpClient(new HangingHandler()) { BaseAddress = new Uri("http://localhost:11434") };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            OllamaHealth.CheckAsync(http, new OllamaOptions(), cancellationToken: cts.Token));
    }

    [Fact]
    public async Task An_Ollama_that_does_not_answer_in_time_is_reported_as_not_reachable()
    {
        using var http = new HttpClient(new HangingHandler()) { BaseAddress = new Uri("http://localhost:11434") };

        var health = await OllamaHealth.CheckAsync(http, new OllamaOptions(), timeout: TimeSpan.FromMilliseconds(50));

        Assert.False(health.Reachable);
    }
}
