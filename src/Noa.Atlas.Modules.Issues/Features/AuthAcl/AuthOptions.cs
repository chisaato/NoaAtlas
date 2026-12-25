namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public static class NoaAuthDefaults
{
    public const string AuthenticationScheme = "NoaBearer";
    public const string PrincipalContextItemKey = "Noa.Atlas.PrincipalContext";
    public const string PatPrefix = "noa_";
}

public static class AuthPolicies
{
    public const string InstanceAdmin = "InstanceAdmin";
}

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public JwtAuthOptions Jwt { get; set; } = new();
    public RefreshTokenOptions RefreshToken { get; set; } = new();
    public CorsAuthOptions Cors { get; set; } = new();
    public string? PublicApiBaseUrl { get; set; }
    public string FrontendBaseUrl { get; set; } = "http://localhost:17482";
    public string[] AllowedFrontendOrigins { get; set; } = [];
    public string? SetupToken { get; set; }
    public DevMockAuthOptions DevMock { get; set; } = new();
    public BootstrapAdminOptions BootstrapAdmin { get; set; } = new();
    public OidcAuthOptions Oidc { get; set; } = new();
}

public sealed class JwtAuthOptions
{
    public string? SigningKey { get; set; }
    public string[] PreviousSigningKeys { get; set; } = [];
    public string? KeyDirectory { get; set; }
    public string Issuer { get; set; } = "Noa.Atlas";
    public string Audience { get; set; } = "Noa.Atlas.Web";
    public int AccessTokenMinutes { get; set; } = 15;
}

public sealed class RefreshTokenOptions
{
    public int SlidingDays { get; set; } = 30;
    public int AbsoluteMaxDays { get; set; } = 90;
}

public sealed class CorsAuthOptions
{
    public string[] AllowedOrigins { get; set; } = [];
}

public sealed class DevMockAuthOptions
{
    public bool Enabled { get; set; }
}

public sealed class BootstrapAdminOptions
{
    public bool Enabled { get; set; }
    public string? Username { get; set; }
    public string? Email { get; set; }
    public string? Password { get; set; }
    public string? DisplayName { get; set; }
}

public sealed class OidcAuthOptions
{
    public List<OidcProviderConfig> Providers { get; set; } = [];
}

public sealed class OidcProviderConfig
{
    public string Key { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Authority { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string[] Scopes { get; set; } = ["openid", "profile", "email"];
    public string GroupsClaim { get; set; } = "groups";
    public bool Enabled { get; set; } = true;
}
