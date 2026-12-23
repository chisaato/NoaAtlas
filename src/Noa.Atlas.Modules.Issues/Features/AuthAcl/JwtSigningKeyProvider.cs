using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed class JwtSigningKeyProvider
{
    public const string KeyFileName = "jwt-signing.key";

    private readonly SymmetricSecurityKey _activeKey;
    private readonly List<SecurityKey> _validationKeys;
    private readonly string _activeKeyId;

    public JwtSigningKeyProvider(
        IOptions<AuthOptions> options,
        IConfiguration configuration,
        IWebHostEnvironment environment,
        ILogger<JwtSigningKeyProvider> logger)
    {
        var jwt = options.Value.Jwt;
        byte[] activeBytes;

        // 严禁将空字符串或纯空白配置视作有效密钥，防止后端重启时产生密钥不一致或启动异常
        if (!string.IsNullOrWhiteSpace(jwt.SigningKey))
        {
            activeBytes = DecodeOrDeriveKeyBytes(jwt.SigningKey.Trim());
        }
        else
        {
            var baseDir = ResolveKeyDirectory(jwt.KeyDirectory, configuration, environment);

            Directory.CreateDirectory(baseDir);
            var keyPath = Path.Combine(baseDir, KeyFileName);
            activeBytes = LoadOrCreatePersistedKey(keyPath, logger);
        }

        _activeKeyId = ComputeKeyId(activeBytes);
        _activeKey = new SymmetricSecurityKey(activeBytes) { KeyId = _activeKeyId };

        _validationKeys = [_activeKey];
        if (jwt.PreviousSigningKeys is { Length: > 0 })
        {
            foreach (var rawPrev in jwt.PreviousSigningKeys)
            {
                if (string.IsNullOrWhiteSpace(rawPrev))
                {
                    continue;
                }

                var prevBytes = DecodeOrDeriveKeyBytes(rawPrev.Trim());
                var prevId = ComputeKeyId(prevBytes);
                if (string.Equals(prevId, _activeKeyId, StringComparison.Ordinal))
                {
                    continue;
                }

                _validationKeys.Add(new SymmetricSecurityKey(prevBytes) { KeyId = prevId });
            }
        }
    }

    public string ActiveKeyId => _activeKeyId;
    public SymmetricSecurityKey ActiveKey => _activeKey;
    public IReadOnlyList<SecurityKey> ValidationKeys => _validationKeys;

    private static string ResolveKeyDirectory(
        string? jwtKeyDirectory,
        IConfiguration configuration,
        IWebHostEnvironment environment)
    {
        // 按 Auth:Jwt:KeyDirectory -> Auth:KeyDirectory -> DataProtection:KeyDirectory -> 默认应用目录 解析
        string?[] candidates =
        [
            jwtKeyDirectory,
            configuration["Auth:KeyDirectory"],
            configuration["DataProtection:KeyDirectory"]
        ];

        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return Path.Combine(environment.ContentRootPath, "App_Data", "auth-keys");
    }

    private static byte[] LoadOrCreatePersistedKey(string keyPath, ILogger logger)
    {
        if (File.Exists(keyPath))
        {
            var existing = File.ReadAllText(keyPath, Encoding.UTF8).Trim();
            if (!string.IsNullOrWhiteSpace(existing))
            {
                return DecodeOrDeriveKeyBytes(existing);
            }
        }

        var generated = RandomNumberGenerator.GetBytes(48);
        var encoded = Convert.ToBase64String(generated);

        var tempPath = $"{keyPath}.{Guid.CreateVersion7():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, encoded, new UTF8Encoding(false));
            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                catch
                {
                    // 某些容器文件系统不支持 chmod，忽略非致命权限设置失败
                }
            }

            try
            {
                File.Move(tempPath, keyPath, overwrite: false);
                logger.LogInformation("已生成并持久化 JWT 签名密钥：{KeyPath}", keyPath);
                return generated;
            }
            catch (IOException) when (File.Exists(keyPath))
            {
                // 并发启动时另一进程先落盘，回读已存在的正式文件保证密钥一致
                var existing = File.ReadAllText(keyPath, Encoding.UTF8).Trim();
                if (!string.IsNullOrWhiteSpace(existing))
                {
                    return DecodeOrDeriveKeyBytes(existing);
                }

                File.Move(tempPath, keyPath, overwrite: true);
                logger.LogInformation("原有 JWT 签名密钥文件为空，已重新写入：{KeyPath}", keyPath);
                return generated;
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // 清理临时文件失败不影响主流程
                }
            }
        }
    }

    private static byte[] DecodeOrDeriveKeyBytes(string value)
    {
        var trimmed = value.Trim();
        try
        {
            var decoded = Convert.FromBase64String(trimmed);
            if (decoded.Length >= 32)
            {
                return decoded;
            }
        }
        catch (FormatException)
        {
            // 非 Base64 明文密钥按 UTF-8 处理，不足 32 字节时做 SHA-256 归一化
        }

        var utf8 = Encoding.UTF8.GetBytes(trimmed);
        return utf8.Length >= 32 ? utf8 : SHA256.HashData(utf8);
    }

    private static string ComputeKeyId(byte[] keyBytes)
    {
        var hash = SHA256.HashData(keyBytes);
        return Convert.ToHexStringLower(hash)[..16];
    }
}
