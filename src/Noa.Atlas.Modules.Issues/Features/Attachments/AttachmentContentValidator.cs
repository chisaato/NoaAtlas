using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Noa.Atlas.Modules.Issues.Features.Attachments;

public sealed record AttachmentValidationResult(
    bool IsValid,
    string? ContentType,
    string? ErrorCode,
    string? ErrorMessage);

public static partial class AttachmentContentValidator
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegMagic = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Gif87aMagic = "GIF87a"u8.ToArray();
    private static readonly byte[] Gif89aMagic = "GIF89a"u8.ToArray();
    private static readonly byte[] RiffMagic = "RIFF"u8.ToArray();
    private static readonly byte[] WebpMagic = "WEBP"u8.ToArray();
    private static readonly byte[] PdfMagic = "%PDF-"u8.ToArray();
    private static readonly byte[] ZipLocalMagic = [0x50, 0x4B, 0x03, 0x04];
    private static readonly byte[] ZipEmptyMagic = [0x50, 0x4B, 0x05, 0x06];
    private static readonly byte[] ZipSpanMagic = [0x50, 0x4B, 0x07, 0x08];
    private static readonly byte[] ElfMagic = [0x7F, 0x45, 0x4C, 0x46];
    private static readonly byte[] WasmMagic = [0x00, 0x61, 0x73, 0x6D];

    private static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".svg", ".svgz", ".html", ".htm", ".xhtml", ".xml", ".xsl", ".xslt",
        ".js", ".mjs", ".cjs", ".ts", ".exe", ".dll", ".so", ".dylib",
        ".elf", ".bin", ".sh", ".bash", ".zsh", ".bat", ".cmd", ".ps1",
        ".msi", ".scr", ".com", ".jar", ".php", ".asp", ".aspx", ".jsp"
    };

    private static readonly HashSet<string> BinaryAllowedMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png", "image/jpeg", "image/webp", "image/gif",
        "application/pdf", "application/zip"
    };

    private static readonly HashSet<string> TextAllowedMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "text/plain", "text/markdown", "application/json"
    };

    private static readonly HashSet<string> BlockedDeclaredMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/svg+xml", "text/html", "application/xhtml+xml", "text/xml", "application/xml",
        "application/javascript", "text/javascript", "application/x-msdownload",
        "application/x-executable", "application/x-elf", "application/x-sh"
    };

    [GeneratedRegex(
        @"<\s*(?:svg|html|script|iframe|object|embed|style|base|form|meta|link|body|head)\b|<!\s*doctype\b|\bjavascript\s*:|\bvbscript\s*:|\bdata\s*:\s*text/html|\bon[a-z]+\s*=",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DangerousMarkupRegex();

    [GeneratedRegex(@"(`+)[^\r\n]*?\1", RegexOptions.CultureInvariant)]
    private static partial Regex InlineCodeRegex();

    // 剥离围栏代码块（``` / ~~~，未闭合则延伸到文末）与行内代码
    private static string StripMarkdownCode(string text)
    {
        var sb = new StringBuilder(text.Length);
        char fenceChar = '\0';
        var fenceLen = 0;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var trimmed = line.TrimStart(' ');
            var indent = line.Length - trimmed.Length;
            if (fenceChar == '\0')
            {
                if (indent <= 3 && trimmed.Length >= 3 && (trimmed[0] == '`' || trimmed[0] == '~'))
                {
                    var c = trimmed[0];
                    var n = 0;
                    while (n < trimmed.Length && trimmed[n] == c) n++;
                    // 反引号围栏的 info 串不得含反引号，否则属于行内代码
                    if (n >= 3 && !(c == '`' && trimmed.AsSpan(n).Contains('`')))
                    {
                        fenceChar = c;
                        fenceLen = n;
                        continue;
                    }
                }
                sb.Append(InlineCodeRegex().Replace(line, " ")).Append('\n');
            }
            else if (indent <= 3 && trimmed.Length >= fenceLen)
            {
                var n = 0;
                while (n < trimmed.Length && trimmed[n] == fenceChar) n++;
                if (n >= fenceLen && string.IsNullOrWhiteSpace(trimmed[n..]))
                {
                    fenceChar = '\0';
                    fenceLen = 0;
                }
            }
        }
        return sb.ToString();
    }

    public static bool IsImage(string contentType) =>
        contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);

    public static string SanitizeFileName(string? rawFileName)
    {
        if (string.IsNullOrWhiteSpace(rawFileName))
        {
            return "attachment";
        }

        // 统一斜杠并只取末尾文件名段，防止路径穿越
        var normalized = rawFileName.Replace('\\', '/');
        var lastSlash = normalized.LastIndexOf('/');
        var baseName = lastSlash >= 0 ? normalized[(lastSlash + 1)..] : normalized;

        var sb = new StringBuilder(baseName.Length);
        foreach (var ch in baseName)
        {
            if (char.IsControl(ch) || ch is '"' or '\'' or ';' or '<' or '>' or '|' or '*' or '?' or ':')
            {
                continue;
            }
            sb.Append(ch);
        }

        var cleaned = sb.ToString().Trim().Trim('.');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return "attachment";
        }

        const int maxLen = 200;
        if (cleaned.Length > maxLen)
        {
            var ext = Path.GetExtension(cleaned);
            if (ext.Length is > 0 and < 32)
            {
                cleaned = string.Concat(cleaned.AsSpan(0, maxLen - ext.Length), ext);
            }
            else
            {
                cleaned = cleaned[..maxLen];
            }
        }

        return cleaned;
    }

    public static AttachmentValidationResult ValidateAndDetect(
        ReadOnlySpan<byte> payload,
        string sanitizedFileName,
        string? declaredContentType)
    {
        if (payload.IsEmpty)
        {
            return Invalid("empty_file", "上传文件不能为空。");
        }

        var ext = Path.GetExtension(sanitizedFileName);
        if (!string.IsNullOrEmpty(ext) && BlockedExtensions.Contains(ext))
        {
            return Invalid("unsupported_media_type", $"不支持的文件扩展名: {ext}");
        }

        var declared = NormalizeMimeType(declaredContentType);
        if (!string.IsNullOrEmpty(declared) && BlockedDeclaredMimeTypes.Contains(declared))
        {
            return Invalid("unsupported_media_type", $"不支持的文件类型: {declared}");
        }

        if (IsExecutableSignature(payload))
        {
            return Invalid("unsupported_media_type", "禁止上传可执行文件。");
        }

        // 优先依据文件头 Magic Bytes 识别二进制白名单类型，绝不盲信客户端 Content-Type
        var sniffedBinary = SniffBinaryMimeType(payload);
        if (sniffedBinary is not null)
        {
            if (!string.IsNullOrEmpty(declared) &&
                declared != "application/octet-stream" &&
                BinaryAllowedMimeTypes.Contains(declared) &&
                !string.Equals(declared, sniffedBinary, StringComparison.OrdinalIgnoreCase))
            {
                return Invalid("content_type_mismatch", $"文件实际类型 ({sniffedBinary}) 与声明类型 ({declared}) 不一致。");
            }

            return new AttachmentValidationResult(true, sniffedBinary, null, null);
        }

        // 若客户端声称图片/PDF/ZIP，但文件头不匹配，一律拦截（防止伪造头部绕过）
        if (!string.IsNullOrEmpty(declared) && BinaryAllowedMimeTypes.Contains(declared))
        {
            return Invalid("invalid_file_signature", $"文件内容与声明类型 ({declared}) 的文件头签名不匹配。");
        }

        // 仅允许明确为文本类的声明或扩展名进入文本嗅探
        var candidateTextMime = ResolveTextMimeType(ext, declared);
        if (candidateTextMime is null)
        {
            return Invalid("unsupported_media_type", "不支持的文件类型。");
        }

        if (payload.IndexOf((byte)0) >= 0)
        {
            return Invalid("invalid_text_payload", "文本文件包含二进制 NUL 字节，已拒绝上传。");
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(payload);
        }
        catch (DecoderFallbackException)
        {
            return Invalid("invalid_text_payload", "文本文件不是有效的 UTF-8 编码。");
        }

        // 拒绝含 SVG/HTML/脚本标记的伪造文本载荷
        // Markdown 允许在围栏/行内代码中书写标记示例，仅检查剥离代码后的裸文本
        var scanText = string.Equals(candidateTextMime, "text/markdown", StringComparison.OrdinalIgnoreCase)
            ? StripMarkdownCode(text)
            : text;
        if (DangerousMarkupRegex().IsMatch(scanText))
        {
            return Invalid("unsafe_text_payload", "检测到疑似 SVG、HTML 或脚本标记，已拒绝上传。");
        }

        if (string.Equals(candidateTextMime, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var _ = JsonDocument.Parse(payload.ToArray());
            }
            catch (JsonException)
            {
                return Invalid("invalid_json_payload", "JSON 文件语法无效。");
            }
        }

        return new AttachmentValidationResult(true, candidateTextMime, null, null);
    }

    private static string? SniffBinaryMimeType(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith(PngMagic)) return "image/png";
        if (data.StartsWith(JpegMagic)) return "image/jpeg";
        if (data.StartsWith(Gif87aMagic) || data.StartsWith(Gif89aMagic)) return "image/gif";
        if (data.Length >= 12 && data[..4].SequenceEqual(RiffMagic) && data.Slice(8, 4).SequenceEqual(WebpMagic))
        {
            return "image/webp";
        }
        if (data.StartsWith(PdfMagic)) return "application/pdf";
        if (data.StartsWith(ZipLocalMagic) || data.StartsWith(ZipEmptyMagic) || data.StartsWith(ZipSpanMagic))
        {
            return "application/zip";
        }
        return null;
    }

    private static bool IsExecutableSignature(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith(ElfMagic) || data.StartsWith(WasmMagic)) return true;
        if (data.Length >= 2 && data[0] == 0x4D && data[1] == 0x5A) return true; // MZ / PE
        if (data.Length >= 2 && data[0] == 0x23 && data[1] == 0x21) return true; // #! shebang
        if (data.Length >= 4)
        {
            // Mach-O 32/64 (big/little endian) & fat binary
            if (data.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xED, 0xFA, 0xCE]) ||
                data.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xED, 0xFA, 0xCF]) ||
                data.StartsWith((ReadOnlySpan<byte>)[0xCE, 0xFA, 0xED, 0xFE]) ||
                data.StartsWith((ReadOnlySpan<byte>)[0xCF, 0xFA, 0xED, 0xFE]) ||
                data.StartsWith((ReadOnlySpan<byte>)[0xCA, 0xFE, 0xBA, 0xBE]))
            {
                return true;
            }
        }
        return false;
    }

    private static string? ResolveTextMimeType(string ext, string? declared)
    {
        if (!string.IsNullOrEmpty(declared) && TextAllowedMimeTypes.Contains(declared))
        {
            return declared;
        }

        return ext.ToLowerInvariant() switch
        {
            ".md" or ".markdown" => "text/markdown",
            ".json" => "application/json",
            ".txt" or ".log" or ".csv" => "text/plain",
            _ => null
        };
    }

    private static string? NormalizeMimeType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var semi = raw.IndexOf(';');
        var mime = (semi >= 0 ? raw[..semi] : raw).Trim().ToLowerInvariant();
        return string.IsNullOrEmpty(mime) ? null : mime;
    }

    private static AttachmentValidationResult Invalid(string code, string message) =>
        new(false, null, code, message);
}
