using Microsoft.AspNetCore.Identity;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed class PasswordService
{
    public const int MinimumPasswordLength = 8;

    private readonly PasswordHasher<UserProfile> _hasher = new();

    public string? ValidateNewPassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            return "密码不能为空。";
        }

        if (password.Length < MinimumPasswordLength)
        {
            return $"密码长度至少需要 {MinimumPasswordLength} 位。";
        }

        return null;
    }

    public string Hash(UserProfile user, string password)
    {
        return _hasher.HashPassword(user, password);
    }

    public bool Verify(UserProfile user, string password)
    {
        if (string.IsNullOrWhiteSpace(user.PasswordHash) || string.IsNullOrEmpty(password))
        {
            return false;
        }

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        return result is PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded;
    }
}
