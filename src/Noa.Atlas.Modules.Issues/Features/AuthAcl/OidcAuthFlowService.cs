using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed record CreateUserFromOidcRequest(
    string Ticket,
    string Username,
    string? DisplayName,
    string? Email,
    string? InviteCode);

public sealed record OidcLinkStartResponse(string AuthorizeUrl);

public sealed record OidcExchangeResponse(
    string Outcome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProviderKey = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReturnUrl = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AccessToken = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? AccessExpiresAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RefreshToken = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? RefreshExpiresAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AuthSessionController.AuthUserDto? User = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Ticket = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProviderDisplayName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Issuer = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Subject = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Email = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DisplayName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AvatarUrl = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CanCreateUser = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CreateUserBlockedReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RequireInvite = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ExpiresAt = null);

public sealed record ExternalIdentityItemDto(
    Guid Id,
    string ProviderKey,
    string Issuer,
    string Subject,
    string? Email,
    string? DisplayName,
    string? AvatarUrl,
    DateTimeOffset LinkedAt,
    DateTimeOffset? LastLoginAt,
    bool CanUnlink);

public sealed record ExternalIdentityListResponse(
    bool HasPassword,
    IReadOnlyList<ExternalIdentityItemDto> Identities);

public sealed record OidcFlowResult<T>(
    int StatusCode,
    T? Value = default,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public bool Succeeded => ErrorCode is null;
    public static OidcFlowResult<T> Ok(T value, int statusCode = StatusCodes.Status200OK) => new(statusCode, value);
    public static OidcFlowResult<T> Fail(int statusCode, string code, string message) => new(statusCode, default, code, message);
}

public sealed record OidcRequestContext(string Scheme, string Host, string? UserAgent, string? RemoteIp);

public sealed class OidcAuthFlowService(
    IssuesDbContext db,
    OidcClientService oidcClient,
    InstanceSettingsService settingsService,
    UserProvisioningService userProvisioningService,
    PasswordService passwordService,
    JwtTokenService jwtTokenService,
    RefreshTokenService refreshTokenService,
    TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<OidcFlowResult<string>> StartFlowAsync(
        string provider,
        string flow,
        Guid? expectedPrincipalId,
        string? returnUrl,
        OidcRequestContext reqCtx,
        CancellationToken ct)
    {
        var config = oidcClient.FindEnabledProvider(provider);
        if (config is null)
        {
            return OidcFlowResult<string>.Fail(StatusCodes.Status404NotFound, "oidc_provider_not_found", "未找到或未启用该 OIDC 提供方。");
        }

        var resolvedReturnUrl = string.IsNullOrWhiteSpace(returnUrl)
            ? oidcClient.ResolveDefaultReturnUrl()
            : returnUrl.Trim();

        if (!oidcClient.IsAllowedReturnUrl(resolvedReturnUrl))
        {
            return OidcFlowResult<string>.Fail(StatusCodes.Status400BadRequest, "invalid_return_url", "不支持的回跳地址。");
        }

        var now = timeProvider.GetUtcNow();
        var rawState = RefreshTokenService.GenerateOpaqueToken();
        var nonce = RefreshTokenService.GenerateOpaqueToken();
        var pkce = oidcClient.GeneratePkce();
        var providerKey = config.Key.Trim().ToLowerInvariant();

        db.OidcAuthStates.Add(new OidcAuthState
        {
            Id = Guid.CreateVersion7(),
            StateHash = RefreshTokenService.HashOpaqueToken(rawState),
            ProviderKey = providerKey,
            Flow = flow,
            CodeVerifier = pkce.CodeVerifier,
            Nonce = nonce,
            ReturnUrl = resolvedReturnUrl,
            ExpectedPrincipalId = expectedPrincipalId,
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(10)
        });
        await db.SaveChangesAsync(ct);

        var callbackUri = oidcClient.BuildCallbackUrl(providerKey, reqCtx.Scheme, reqCtx.Host);
        var authorizeUrl = await oidcClient.BuildAuthorizeUrlAsync(config, callbackUri, rawState, nonce, pkce.CodeChallenge, ct);
        return OidcFlowResult<string>.Ok(authorizeUrl);
    }

    public async Task<string> HandleCallbackAsync(
        string provider,
        string? code,
        string? state,
        string? error,
        OidcRequestContext reqCtx,
        CancellationToken ct)
    {
        var fallbackUrl = oidcClient.ResolveDefaultReturnUrl();
        var config = oidcClient.FindEnabledProvider(provider);
        if (config is null)
        {
            return AppendQuery(fallbackUrl, "error", "oidc_provider_not_found");
        }

        if (string.IsNullOrWhiteSpace(state))
        {
            return AppendQuery(fallbackUrl, "error", "invalid_state");
        }

        var now = timeProvider.GetUtcNow();
        var stateHash = RefreshTokenService.HashOpaqueToken(state);
        OidcAuthState? authState;

        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            authState = await db.OidcAuthStates
                .FromSqlInterpolated($"SELECT * FROM issues.oidc_auth_states WHERE state_hash = {stateHash} FOR UPDATE")
                .FirstOrDefaultAsync(ct);

            if (authState is null ||
                authState.ConsumedAt.HasValue ||
                now >= authState.ExpiresAt ||
                !string.Equals(authState.ProviderKey, config.Key.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return AppendQuery(authState?.ReturnUrl ?? fallbackUrl, "error", "invalid_state");
            }

            authState.ConsumedAt = now;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        var targetReturnUrl = authState.ReturnUrl;

        if (!string.IsNullOrWhiteSpace(error))
        {
            return AppendQuery(targetReturnUrl, "error", error.Trim());
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return AppendQuery(targetReturnUrl, "error", "missing_code");
        }

        var providerKey = config.Key.Trim().ToLowerInvariant();
        OidcUserClaims claims;
        try
        {
            var callbackUri = oidcClient.BuildCallbackUrl(providerKey, reqCtx.Scheme, reqCtx.Host);
            claims = await oidcClient.ExchangeCodeAndValidateIdTokenAsync(
                config,
                code,
                callbackUri,
                authState.CodeVerifier,
                authState.Nonce,
                ct);
        }
        catch
        {
            return AppendQuery(targetReturnUrl, "error", "oidc_token_validation_failed");
        }

        // 严格仅按 (issuer, subject) 查找外部身份；严禁使用邮箱匹配任何本地账号
        var existingIdentity = await db.ExternalIdentities
            .Include(x => x.Principal!)
                .ThenInclude(p => p.UserProfile)
            .FirstOrDefaultAsync(x => x.Issuer == claims.Issuer && x.Subject == claims.Subject, ct);

        if (string.Equals(authState.Flow, "Link", StringComparison.Ordinal))
        {
            return await CompleteLinkCallbackAsync(authState, existingIdentity, claims, providerKey, targetReturnUrl, now, ct);
        }

        return await CompleteLoginCallbackAsync(existingIdentity, claims, providerKey, targetReturnUrl, now, ct);
    }

    public async Task<OidcFlowResult<OidcExchangeResponse>> ExchangeCodeAsync(
        string? code,
        OidcRequestContext reqCtx,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return OidcFlowResult<OidcExchangeResponse>.Fail(StatusCodes.Status400BadRequest, "missing_exchange_code", "缺少交换码。");
        }

        var now = timeProvider.GetUtcNow();
        var codeHash = RefreshTokenService.HashOpaqueToken(code);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var exchange = await db.OidcExchangeCodes
            .FromSqlInterpolated($"SELECT * FROM issues.oidc_exchange_codes WHERE code_hash = {codeHash} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (exchange is null || exchange.ConsumedAt.HasValue || now >= exchange.ExpiresAt)
        {
            return OidcFlowResult<OidcExchangeResponse>.Fail(StatusCodes.Status401Unauthorized, "exchange_code_invalid", "交换码无效或已过期，请重新发起登录。");
        }

        exchange.ConsumedAt = now;
        await db.SaveChangesAsync(ct);

        if (string.Equals(exchange.OutcomeType, "Linked", StringComparison.Ordinal))
        {
            await tx.CommitAsync(ct);
            return OidcFlowResult<OidcExchangeResponse>.Ok(new OidcExchangeResponse(
                Outcome: "linked",
                ProviderKey: exchange.ProviderKey,
                ReturnUrl: exchange.ReturnUrl));
        }

        if (string.Equals(exchange.OutcomeType, "Session", StringComparison.Ordinal))
        {
            var principal = await db.Principals
                .Include(p => p.UserProfile)
                .FirstOrDefaultAsync(p => p.Id == exchange.PrincipalId, ct);

            if (principal?.UserProfile is null || principal.UserProfile.IsDisabled)
            {
                await tx.CommitAsync(ct);
                return OidcFlowResult<OidcExchangeResponse>.Fail(StatusCodes.Status403Forbidden, "user_disabled", "该账号已被停用或不存在。");
            }

            var refresh = await refreshTokenService.IssueFamilyAsync(principal.Id, reqCtx.UserAgent, reqCtx.RemoteIp, ct);
            var access = jwtTokenService.Issue(principal, principal.UserProfile, refresh.FamilyId);

            await tx.CommitAsync(ct);
            return OidcFlowResult<OidcExchangeResponse>.Ok(new OidcExchangeResponse(
                Outcome: "session",
                AccessToken: access.Token,
                AccessExpiresAt: access.ExpiresAt,
                RefreshToken: refresh.Token,
                RefreshExpiresAt: refresh.ExpiresAt,
                User: AuthSessionController.ToUserDto(principal, principal.UserProfile)));
        }

        var ticketEntity = await db.PendingLinkTickets
            .FirstOrDefaultAsync(t => t.Id == exchange.PendingLinkTicketId, ct);

        if (ticketEntity is null || ticketEntity.ConsumedAt.HasValue || now >= ticketEntity.ExpiresAt)
        {
            await tx.CommitAsync(ct);
            return OidcFlowResult<OidcExchangeResponse>.Fail(StatusCodes.Status401Unauthorized, "pending_link_expired", "绑定票据已过期，请重新通过 OIDC 登录。");
        }

        var plainTicket = $"plt_{RefreshTokenService.GenerateOpaqueToken()}";
        ticketEntity.TicketHash = RefreshTokenService.HashOpaqueToken(plainTicket);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var groups = ParseGroups(ticketEntity.GroupsJson);
        var snapshot = await settingsService.GetSnapshotAsync(ct);
        var policy = InstanceSettingsService.EvaluateOidcCreatePolicy(snapshot, ticketEntity.ProviderKey, groups);
        var providerCfg = oidcClient.FindEnabledProvider(ticketEntity.ProviderKey);

        return OidcFlowResult<OidcExchangeResponse>.Ok(new OidcExchangeResponse(
            Outcome: "pending_link",
            ProviderKey: ticketEntity.ProviderKey,
            Ticket: plainTicket,
            ProviderDisplayName: providerCfg?.DisplayName ?? ticketEntity.ProviderKey,
            Issuer: ticketEntity.Issuer,
            Subject: ticketEntity.Subject,
            Email: ticketEntity.Email,
            DisplayName: ticketEntity.DisplayName,
            AvatarUrl: ticketEntity.AvatarUrl,
            CanCreateUser: policy.CanCreateUser,
            CreateUserBlockedReason: policy.BlockedReason,
            RequireInvite: policy.RequireInvite,
            ExpiresAt: ticketEntity.ExpiresAt));
    }

    public async Task<OidcFlowResult<AuthSessionController.AuthSessionResponse>> LinkExistingAsync(
        string ticketRaw,
        string loginRaw,
        string password,
        OidcRequestContext reqCtx,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ticketRaw) || string.IsNullOrWhiteSpace(loginRaw) || string.IsNullOrEmpty(password))
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_request", "票据、本地账号与密码均不能为空。");
        }

        var now = timeProvider.GetUtcNow();
        var ticketHash = RefreshTokenService.HashOpaqueToken(ticketRaw);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var ticket = await db.PendingLinkTickets
            .FromSqlInterpolated($"SELECT * FROM issues.pending_link_tickets WHERE ticket_hash = {ticketHash} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (ticket is null || ticket.ConsumedAt.HasValue || now >= ticket.ExpiresAt)
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status401Unauthorized, "pending_link_invalid", "绑定票据无效或已过期。");
        }

        var login = loginRaw.Trim().ToLowerInvariant();
        var user = await db.Users
            .Include(u => u.Principal)
            .FirstOrDefaultAsync(u => u.Username == login || (u.Email != null && u.Email == login), ct);

        // 密码错误时不消费票据，允许用户纠正输入后重试
        if (user?.Principal is null || string.IsNullOrWhiteSpace(user.PasswordHash) || !passwordService.Verify(user, password))
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status401Unauthorized, "invalid_credentials", "本地账号或密码错误。");
        }

        if (user.IsDisabled)
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status403Forbidden, "user_disabled", "目标本地账号已停用。");
        }

        var alreadyBound = await db.ExternalIdentities
            .AnyAsync(x => x.Issuer == ticket.Issuer && x.Subject == ticket.Subject, ct);
        if (alreadyBound)
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status409Conflict, "identity_already_linked", "该外部身份已绑定其他账号。");
        }

        db.ExternalIdentities.Add(new ExternalIdentity
        {
            Id = Guid.CreateVersion7(),
            PrincipalId = user.PrincipalId,
            ProviderKey = ticket.ProviderKey,
            Issuer = ticket.Issuer,
            Subject = ticket.Subject,
            Email = ticket.Email,
            DisplayName = ticket.DisplayName,
            AvatarUrl = ticket.AvatarUrl,
            LinkedAt = now,
            LastLoginAt = now
        });

        ticket.ConsumedAt = now;
        await db.SaveChangesAsync(ct);

        var refresh = await refreshTokenService.IssueFamilyAsync(user.PrincipalId, reqCtx.UserAgent, reqCtx.RemoteIp, ct);
        var access = jwtTokenService.Issue(user.Principal, user, refresh.FamilyId);

        await tx.CommitAsync(ct);
        return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Ok(new AuthSessionController.AuthSessionResponse(
            access.Token,
            access.ExpiresAt,
            refresh.Token,
            refresh.ExpiresAt,
            AuthSessionController.ToUserDto(user.Principal, user)));
    }

    public async Task<OidcFlowResult<AuthSessionController.AuthSessionResponse>> CreateUserFromOidcAsync(
        CreateUserFromOidcRequest req,
        OidcRequestContext reqCtx,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Ticket) || string.IsNullOrWhiteSpace(req.Username))
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_request", "绑定票据和用户名不能为空。");
        }

        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Kind == PrincipalKind.Human, ct))
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status403Forbidden, "setup_required", "实例尚未完成初始化，请先通过开箱引导创建首个管理员账号。");
        }

        var now = timeProvider.GetUtcNow();
        var ticketHash = RefreshTokenService.HashOpaqueToken(req.Ticket);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var ticket = await db.PendingLinkTickets
            .FromSqlInterpolated($"SELECT * FROM issues.pending_link_tickets WHERE ticket_hash = {ticketHash} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (ticket is null || ticket.ConsumedAt.HasValue || now >= ticket.ExpiresAt)
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status401Unauthorized, "pending_link_invalid", "绑定票据无效或已过期。");
        }

        var groups = ParseGroups(ticket.GroupsJson);
        var snapshot = await settingsService.GetSnapshotAsync(ct);
        var policy = InstanceSettingsService.EvaluateOidcCreatePolicy(snapshot, ticket.ProviderKey, groups);

        if (!policy.CanCreateUser)
        {
            var code = policy.BlockedCode ?? "oidc_signup_disabled";
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status403Forbidden, code, policy.BlockedReason ?? "当前实例不允许通过该 OIDC 提供方创建新账号。");
        }

        if (policy.RequireInvite)
        {
            if (string.IsNullOrWhiteSpace(req.InviteCode))
            {
                return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                    StatusCodes.Status400BadRequest, "invite_code_required", "当前 OIDC 创号策略要求提供有效邀请码。");
            }

            var inviteResult = await settingsService.TryConsumeInviteCodeAsync(req.InviteCode, ct);
            if (!inviteResult.Succeeded)
            {
                return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    inviteResult.ErrorCode ?? "invalid_invite_code",
                    inviteResult.ErrorMessage ?? "邀请码无效。");
            }
        }

        if (await db.ExternalIdentities.AnyAsync(x => x.Issuer == ticket.Issuer && x.Subject == ticket.Subject, ct))
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status409Conflict, "identity_already_linked", "该外部身份已绑定其他账号。");
        }

        var username = UserProvisioningService.NormalizeUsername(req.Username);
        if (!UserProvisioningService.IsValidUsername(username))
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_username", "用户名须为 2–32 位小写字母、数字、点、下划线或连字符，且以字母或数字开头。");
        }

        if (await db.Users.AnyAsync(u => u.Username == username, ct))
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status409Conflict, "username_already_exists", $"用户名 '{username}' 已被使用。");
        }

        var email = UserProvisioningService.NormalizeEmail(req.Email);
        if (email is not null && !UserProvisioningService.IsValidEmail(email))
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_email", "邮箱格式不正确。");
        }

        if (email is not null && await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status409Conflict, "email_already_exists", $"邮箱 '{email}' 已被使用。");
        }

        var displayName = string.IsNullOrWhiteSpace(req.DisplayName)
            ? (ticket.DisplayName ?? username)
            : req.DisplayName.Trim();

        // 绝不将首个或任何 OIDC 新建用户自动提权为超管
        Principal principal;
        try
        {
            principal = await userProvisioningService.CreateHumanUserAsync(
                username,
                displayName,
                email,
                plainPassword: null,
                isInstanceAdmin: false,
                ct: ct);
        }
        catch (DbUpdateException ex) when (UserProvisioningService.TryMapUserUniqueViolation(ex, out var code, out var message))
        {
            return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Fail(
                StatusCodes.Status409Conflict, code, message);
        }

        db.ExternalIdentities.Add(new ExternalIdentity
        {
            Id = Guid.CreateVersion7(),
            PrincipalId = principal.Id,
            ProviderKey = ticket.ProviderKey,
            Issuer = ticket.Issuer,
            Subject = ticket.Subject,
            Email = ticket.Email,
            DisplayName = ticket.DisplayName,
            AvatarUrl = ticket.AvatarUrl,
            LinkedAt = now,
            LastLoginAt = now
        });

        ticket.ConsumedAt = now;
        await db.SaveChangesAsync(ct);

        var refresh = await refreshTokenService.IssueFamilyAsync(principal.Id, reqCtx.UserAgent, reqCtx.RemoteIp, ct);
        var access = jwtTokenService.Issue(principal, principal.UserProfile!, refresh.FamilyId);

        await tx.CommitAsync(ct);
        return OidcFlowResult<AuthSessionController.AuthSessionResponse>.Ok(
            new AuthSessionController.AuthSessionResponse(
                access.Token,
                access.ExpiresAt,
                refresh.Token,
                refresh.ExpiresAt,
                AuthSessionController.ToUserDto(principal, principal.UserProfile!)),
            StatusCodes.Status201Created);
    }

    public async Task<ExternalIdentityListResponse> ListIdentitiesAsync(Guid principalId, bool hasPassword, CancellationToken ct)
    {
        var identities = await db.ExternalIdentities
            .AsNoTracking()
            .Where(x => x.PrincipalId == principalId)
            .OrderByDescending(x => x.LinkedAt)
            .ToListAsync(ct);

        var canUnlink = hasPassword || identities.Count > 1;
        var items = identities
            .Select(x => new ExternalIdentityItemDto(
                x.Id,
                x.ProviderKey,
                x.Issuer,
                x.Subject,
                x.Email,
                x.DisplayName,
                x.AvatarUrl,
                x.LinkedAt,
                x.LastLoginAt,
                canUnlink))
            .ToArray();

        return new ExternalIdentityListResponse(hasPassword, items);
    }

    public async Task<OidcFlowResult<bool>> UnlinkIdentityAsync(Guid principalId, Guid identityId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        // 对用户行加锁，串行化同一用户的并发解绑与无密码校验
        var user = await db.Users
            .FromSqlInterpolated($"SELECT * FROM issues.users WHERE principal_id = {principalId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (user is null)
        {
            return OidcFlowResult<bool>.Fail(StatusCodes.Status404NotFound, "user_not_found", "未找到当前用户。");
        }

        var identities = await db.ExternalIdentities
            .Where(x => x.PrincipalId == principalId)
            .ToListAsync(ct);

        var target = identities.FirstOrDefault(x => x.Id == identityId);
        if (target is null)
        {
            return OidcFlowResult<bool>.Fail(StatusCodes.Status404NotFound, "identity_not_found", "未找到对应外部身份绑定。");
        }

        if (string.IsNullOrWhiteSpace(user.PasswordHash) && identities.Count <= 1)
        {
            await tx.RollbackAsync(ct);
            return OidcFlowResult<bool>.Fail(
                StatusCodes.Status409Conflict,
                "cannot_unlink_last_identity",
                "当前账号未设置本地密码，不能解绑最后一个外部身份，请先设置本地密码。");
        }

        db.ExternalIdentities.Remove(target);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return OidcFlowResult<bool>.Ok(true, StatusCodes.Status204NoContent);
    }

    private async Task<string> CompleteLinkCallbackAsync(
        OidcAuthState authState,
        ExternalIdentity? existingIdentity,
        OidcUserClaims claims,
        string providerKey,
        string targetReturnUrl,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (!authState.ExpectedPrincipalId.HasValue)
        {
            return AppendQuery(targetReturnUrl, "error", "invalid_link_state");
        }

        var targetUser = await db.Users
            .Include(u => u.Principal)
            .FirstOrDefaultAsync(u => u.PrincipalId == authState.ExpectedPrincipalId.Value, ct);

        if (targetUser?.Principal is null || targetUser.IsDisabled)
        {
            return AppendQuery(targetReturnUrl, "error", "account_disabled");
        }

        if (existingIdentity is not null)
        {
            if (existingIdentity.PrincipalId != targetUser.PrincipalId)
            {
                return AppendQuery(targetReturnUrl, "error", "identity_already_linked");
            }

            existingIdentity.Email = claims.Email;
            existingIdentity.DisplayName = claims.DisplayName;
            existingIdentity.AvatarUrl = claims.AvatarUrl;
            existingIdentity.LastLoginAt = now;
        }
        else
        {
            db.ExternalIdentities.Add(new ExternalIdentity
            {
                Id = Guid.CreateVersion7(),
                PrincipalId = targetUser.PrincipalId,
                ProviderKey = providerKey,
                Issuer = claims.Issuer,
                Subject = claims.Subject,
                Email = claims.Email,
                DisplayName = claims.DisplayName,
                AvatarUrl = claims.AvatarUrl,
                LinkedAt = now,
                LastLoginAt = now
            });
        }

        var exchangeCode = CreateExchangeCode("Linked", targetUser.PrincipalId, null, providerKey, targetReturnUrl, now);
        await db.SaveChangesAsync(ct);
        return AppendQuery(targetReturnUrl, "code", exchangeCode);
    }

    private async Task<string> CompleteLoginCallbackAsync(
        ExternalIdentity? existingIdentity,
        OidcUserClaims claims,
        string providerKey,
        string targetReturnUrl,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (existingIdentity?.Principal?.UserProfile is not null)
        {
            if (existingIdentity.Principal.UserProfile.IsDisabled)
            {
                return AppendQuery(targetReturnUrl, "error", "account_disabled");
            }

            existingIdentity.LastLoginAt = now;
            existingIdentity.Email = claims.Email;
            existingIdentity.DisplayName = claims.DisplayName;
            existingIdentity.AvatarUrl = claims.AvatarUrl;

            var exchangeCode = CreateExchangeCode("Session", existingIdentity.PrincipalId, null, providerKey, targetReturnUrl, now);
            await db.SaveChangesAsync(ct);
            return AppendQuery(targetReturnUrl, "code", exchangeCode);
        }

        var ticket = new PendingLinkTicket
        {
            Id = Guid.CreateVersion7(),
            TicketHash = null,
            ProviderKey = providerKey,
            Issuer = claims.Issuer,
            Subject = claims.Subject,
            Email = claims.Email,
            DisplayName = claims.DisplayName,
            AvatarUrl = claims.AvatarUrl,
            GroupsJson = JsonSerializer.Serialize(claims.Groups, JsonOptions),
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(10)
        };
        db.PendingLinkTickets.Add(ticket);

        var pendingExchangeCode = CreateExchangeCode("PendingLink", null, ticket.Id, providerKey, targetReturnUrl, now);
        await db.SaveChangesAsync(ct);
        return AppendQuery(targetReturnUrl, "code", pendingExchangeCode);
    }

    private string CreateExchangeCode(
        string outcomeType,
        Guid? principalId,
        Guid? pendingLinkTicketId,
        string providerKey,
        string returnUrl,
        DateTimeOffset now)
    {
        var rawCode = RefreshTokenService.GenerateOpaqueToken();
        db.OidcExchangeCodes.Add(new OidcExchangeCode
        {
            Id = Guid.CreateVersion7(),
            CodeHash = RefreshTokenService.HashOpaqueToken(rawCode),
            OutcomeType = outcomeType,
            PrincipalId = principalId,
            PendingLinkTicketId = pendingLinkTicketId,
            ProviderKey = providerKey,
            ReturnUrl = returnUrl,
            CreatedAt = now,
            ExpiresAt = now.AddSeconds(60)
        });
        return rawCode;
    }

    private static string AppendQuery(string url, string key, string value)
    {
        var separator = url.Contains('?') ? '&' : '?';
        return $"{url}{separator}{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value)}";
    }

    private static string[] ParseGroups(string? groupsJson)
    {
        if (string.IsNullOrWhiteSpace(groupsJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<string[]>(groupsJson, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
