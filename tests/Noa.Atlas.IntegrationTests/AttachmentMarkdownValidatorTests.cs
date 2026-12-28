using System.Text;
using Noa.Atlas.Modules.Issues.Features.Attachments;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class AttachmentMarkdownValidatorTests
{
    private static AttachmentValidationResult Validate(string content, string fileName = "doc.md", string? mime = "text/markdown") =>
        AttachmentContentValidator.ValidateAndDetect(Encoding.UTF8.GetBytes(content), fileName, mime);

    [Fact]
    public void Markdown_FencedCodeBlocks_WithScriptAndStyle_AreAllowed()
    {
        var md = "# 示例\n\n```vue\n<script setup>\nconst a = 1\n</script>\n<style>body{}</style>\n<button onclick=\"x()\">ok</button>\n```\n\n~~~html\n<body><svg onload=1></svg></body>\n~~~\n";
        var result = Validate(md);
        Assert.True(result.IsValid, result.ErrorMessage);
        Assert.Equal("text/markdown", result.ContentType);
    }

    [Fact]
    public void Markdown_InlineCode_IsAllowed()
    {
        var result = Validate("使用 `<script>` 标签或 ``<style>`` 时请注意转义。\n");
        Assert.True(result.IsValid, result.ErrorMessage);
    }

    [Theory]
    [InlineData("# t\n\n<script>alert(1)</script>\n")]
    [InlineData("<!doctype html><html><body>x</body></html>")]
    [InlineData("<svg onload=alert(1)></svg>")]
    [InlineData("```\nok\n```\n\n<script>alert(1)</script>\n")]
    [InlineData("`ok`\n<svg onload=alert(1)>")]
    [InlineData("[x](javascript:alert(1))")]
    public void Markdown_BareDangerousMarkup_IsRejected(string content)
    {
        var result = Validate(content);
        Assert.False(result.IsValid);
        Assert.Equal("unsafe_text_payload", result.ErrorCode);
    }

    [Theory]
    [InlineData("```\n<script>x</script>\n```", "a.txt", "text/plain")]
    [InlineData("{\"a\":\"<script>\"}", "a.json", "application/json")]
    public void NonMarkdownText_KeepsStrictValidation(string content, string fileName, string mime)
    {
        var result = Validate(content, fileName, mime);
        Assert.False(result.IsValid);
        Assert.Equal("unsafe_text_payload", result.ErrorCode);
    }
}
