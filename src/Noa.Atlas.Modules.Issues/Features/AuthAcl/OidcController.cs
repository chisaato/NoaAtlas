using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

[ApiController]
[Route("api/auth")]
public sealed class OidcController(
    IssuesDbContext db,
    OidcClientService oidcClient,
    InstanceSettingsService settingsService,
    UserProvisioningService userProvisioningService,
    PasswordService passwordService,
    JwtTokenService jwtTokenService,
    RefreshTokenService refreshTokenService,
    ICurrentPrincipalAccessor principalAccessor,
    TimeProvider timeProvider) : ControllerBase
{
    public sealed record LinkStartRequest(string? ReturnUrl);
    public sealed record ExchangeRequest(string Code);
    public sealed record LinkExistingRequest(string Ticket, string Login, string Password);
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

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [AllowAnonymous]
    [HttpGet("oidc/{provider}/login")]
    [EndpointName("startOidcLogin")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> LoginStart(
        string provider,
        [FromQuery] string? returnUrl,
        CancellationToken ct)
    {
        var config = oidcClient.FindEnabledProvider(provider);
        if (config is null)
        {
            return NotFound(new ApiErrorResponse("oidc_provider_not_found", "未找到或未启用该 OIDC 提供方。"));
        }

        var resolvedReturnUrl = string.IsNullOrWhiteSpace(returnUrl)
            ? oidcClient.ResolveDefaultReturnUrl()
            : returnUrl.Trim();

        if (!oidcClient.IsAllowedReturnUrl(resolvedReturnUrl))
        {
            return BadRequest(new ApiErrorResponse("invalid_return_url", "不支持的回跳地址。"));
        }

        var authorizeUrl = await CreateStateAndAuthorizeUrlAsync(
            config,
            flow: "Login",
            expectedPrincipalId: null,
            resolvedReturnUrl,
            ct);

        return Redirect(authorizeUrl);
    }

    [HttpPost("oidc/{provider}/link/start")]
    [EndpointName("startOidcLink")]
    [ProducesResponseType<OidcLinkStartResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OidcLinkStartResponse>> LinkStart(
        string provider,
        [FromBody] LinkStartRequest? req,
        CancellationToken ct)
    {
        var config = oidcClient.FindEnabledProvider(provider);
        if (config is null)
        {
            return NotFound(new ApiErrorResponse("oidc_provider_not_found", "未找到或未启用该 OIDC 提供方。"));
        }

        var resolvedReturnUrl = string.IsNullOrWhiteSpace(req?.ReturnUrl)
            ? oidcClient.ResolveDefaultReturnUrl()
            : req.ReturnUrl.Trim();

        if (!oidcClient.IsAllowedReturnUrl(resolvedReturnUrl))
        {
            return BadRequest(new ApiErrorResponse("invalid_return_url", "不支持的回跳地址。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var authorizeUrl = await CreateStateAndAuthorizeUrlAsync(
            config,
            flow: "Link",
            expectedPrincipalId: current.PrincipalId,
            resolvedReturnUrl,
            ct);

        return Ok(new OidcLinkStartResponse(authorizeUrl));
    }

    [AllowAnonymous]
    [HttpGet("oidc/{provider}/callback")]
    [EndpointName("oidcCallback")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public async Task<IActionResult> Callback(
        string provider,
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error,
        CancellationToken ct)
    {
        var fallbackUrl = oidcClient.ResolveDefaultReturnUrl();
        var config = oidcClient.FindEnabledProvider(provider);
        if (config is null)
        {
            return Redirect(AppendQuery(fallbackUrl, "error", "oidc_provider_not_found"));
        }

        if (string.IsNullOrWhiteSpace(state))
        {
            return Redirect(AppendQuery(fallbackUrl, "error", "invalid_state"));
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
                return Redirect(AppendQuery(authState?.ReturnUrl ?? fallbackUrl, "error", "invalid_state"));
            }

            authState.ConsumedAt = now;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        var targetReturnUrl = authState.ReturnUrl;

        if (!string.IsNullOrWhiteSpace(error))
        {
            return Redirect(AppendQuery(targetReturnUrl, "error", error.Trim()));
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return Redirect(AppendQuery(targetReturnUrl, "error", "missing_code"));
        }

        OidcUserClaims claims;
        try
        {
            var callbackUri = BuildCallbackUrl(config.Key.Trim().ToLowerInvariant());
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
            return Redirect(AppendQuery(targetReturnUrl, "error", "oidc_token_validation_failed"));
        }

        // 严格仅按 (issuer, subject) 查找外部身份；严禁使用邮箱匹配任何本地账号
        var existingIdentity = await db.ExternalIdentities
            .Include(x => x.Principal!)
                .ThenInclude(p => p.UserProfile)
            .FirstOrDefaultAsync(x => x.Issuer == claims.Issuer && x.Subject == claims.Subject, ct);

        if (string.Equals(authState.Flow, "Link", StringComparison.Ordinal))
        {
            if (!authState.ExpectedPrincipalId.HasValue)
            {
                return Redirect(AppendQuery(targetReturnUrl, "error", "invalid_link_state"));
            }

            var targetUser = await db.Users
                .Include(u => u.Principal)
                .FirstOrDefaultAsync(u => u.PrincipalId == authState.ExpectedPrincipalId.Value, ct);

            if (targetUser?.Principal is null || targetUser.IsDisabled)
            {
                return Redirect(AppendQuery(targetReturnUrl, "error", "account_disabled"));
            }

            if (existingIdentity is not null)
            {
                if (existingIdentity.PrincipalId != targetUser.PrincipalId)
                {
                    return Redirect(AppendQuery(targetReturnUrl, "error", "identity_already_linked"));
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
                    ProviderKey = config.Key.Trim().ToLowerInvariant(),
                    Issuer = claims.Issuer,
                    Subject = claims.Subject,
                    Email = claims.Email,
                    DisplayName = claims.DisplayName,
                    AvatarUrl = claims.AvatarUrl,
                    LinkedAt = now,
                    LastLoginAt = now
                });
            }

            var exchangeCode = CreateExchangeCode(
                outcomeType: "Linked",
                principalId: targetUser.PrincipalId,
                pendingLinkTicketId: null,
                providerKey: config.Key.Trim().ToLowerInvariant(),
                returnUrl: targetReturnUrl,
                now);

            await db.SaveChangesAsync(ct);
            return Redirect(AppendQuery(targetReturnUrl, "code", exchangeCode));
        }

        // Login 流程
        if (existingIdentity?.Principal?.UserProfile is not null)
        {
            if (existingIdentity.Principal.UserProfile.IsDisabled)
            {
                return Redirect(AppendQuery(targetReturnUrl, "error", "account_disabled"));
            }

            existingIdentity.LastLoginAt = now;
            existingIdentity.Email = claims.Email;
            existingIdentity.DisplayName = claims.DisplayName;
            existingIdentity.AvatarUrl = claims.AvatarUrl;

            var exchangeCode = CreateExchangeCode(
                outcomeType: "Session",
                principalId: existingIdentity.PrincipalId,
                pendingLinkTicketId: null,
                providerKey: config.Key.Trim().ToLowerInvariant(),
                returnUrl: targetReturnUrl,
                now);

            await db.SaveChangesAsync(ct);
            return Redirect(AppendQuery(targetReturnUrl, "code", exchangeCode));
        }

        // 未绑定：创建 PendingLinkTicket（不直接下发到 URL，仅通过一次性交换码取回）
        var ticket = new PendingLinkTicket
        {
            Id = Guid.CreateVersion7(),
            TicketHash = null,
            ProviderKey = config.Key.Trim().ToLowerInvariant(),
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

        var pendingExchangeCode = CreateExchangeCode(
            outcomeType: "PendingLink",
            principalId: null,
            pendingLinkTicketId: ticket.Id,
            providerKey: config.Key.Trim().ToLowerInvariant(),
            returnUrl: targetReturnUrl,
            now);

        await db.SaveChangesAsync(ct);
        return Redirect(AppendQuery(targetReturnUrl, "code", pendingExchangeCode));
    }

    [AllowAnonymous]
    [HttpPost("oidc/exchange")]
    [EndpointName("exchangeOidcCode")]
    [ProducesResponseType<OidcExchangeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<OidcExchangeResponse>> Exchange([FromBody] ExchangeRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Code))
        {
            return BadRequest(new ApiErrorResponse("missing_exchange_code", "缺少交换码。"));
        }

        var now = timeProvider.GetUtcNow();
        var codeHash = RefreshTokenService.HashOpaqueToken(req.Code);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var exchange = await db.OidcExchangeCodes
            .FromSqlInterpolated($"SELECT * FROM issues.oidc_exchange_codes WHERE code_hash = {codeHash} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (exchange is null || exchange.ConsumedAt.HasValue || now >= exchange.ExpiresAt)
        {
            return Unauthorized(new ApiErrorResponse("exchange_code_invalid", "交换码无效或已过期，请重新发起登录。"));
        }

        exchange.ConsumedAt = now;
        await db.SaveChangesAsync(ct);

        if (string.Equals(exchange.OutcomeType, "Linked", StringComparison.Ordinal))
        {
            await tx.CommitAsync(ct);
            return Ok(new OidcExchangeResponse(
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
                return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse("user_disabled", "该账号已被停用或不存在。"));
            }

            var refresh = await refreshTokenService.IssueFamilyAsync(
                principal.Id,
                Request.Headers.UserAgent.FirstOrDefault(),
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                ct);
            var access = jwtTokenService.Issue(principal, principal.UserProfile, refresh.FamilyId);

            await tx.CommitAsync(ct);
            return Ok(new OidcExchangeResponse(
                Outcome: "session",
                AccessToken: access.Token,
                AccessExpiresAt: access.ExpiresAt,
                RefreshToken: refresh.Token,
                RefreshExpiresAt: refresh.ExpiresAt,
                User: AuthSessionController.ToUserDto(principal, principal.UserProfile)));
        }

        // PendingLink：在此刻生成一次性明文票据并落盘哈希，确保 URL 从未携带票据
        var ticketEntity = await db.PendingLinkTickets
            .FirstOrDefaultAsync(t => t.Id == exchange.PendingLinkTicketId, ct);

        if (ticketEntity is null || ticketEntity.ConsumedAt.HasValue || now >= ticketEntity.ExpiresAt)
        {
            await tx.CommitAsync(ct);
            return Unauthorized(new ApiErrorResponse("pending_link_expired", "绑定票据已过期，请重新通过 OIDC 登录。"));
        }

        var plainTicket = $"plt_{RefreshTokenService.GenerateOpaqueToken()}";
        ticketEntity.TicketHash = RefreshTokenService.HashOpaqueToken(plainTicket);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var groups = ParseGroups(ticketEntity.GroupsJson);
        var snapshot = await settingsService.GetSnapshotAsync(ct);
        var policy = InstanceSettingsService.EvaluateOidcCreatePolicy(snapshot, ticketEntity.ProviderKey, groups);
        var providerCfg = oidcClient.FindEnabledProvider(ticketEntity.ProviderKey);

        return Ok(new OidcExchangeResponse(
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

    [AllowAnonymous]
    [HttpPost("oidc/link-existing")]
    [EndpointName("linkExistingAccountWithOidc")]
    [ProducesResponseType<AuthSessionController.AuthSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthSessionController.AuthSessionResponse>> LinkExisting([FromBody] LinkExistingRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Ticket) || string.IsNullOrWhiteSpace(req.Login) || string.IsNullOrEmpty(req.Password))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "票据、本地账号与密码均不能为空。"));
        }

        var now = timeProvider.GetUtcNow();
        var ticketHash = RefreshTokenService.HashOpaqueToken(req.Ticket);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var ticket = await db.PendingLinkTickets
            .FromSqlInterpolated($"SELECT * FROM issues.pending_link_tickets WHERE ticket_hash = {ticketHash} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (ticket is null || ticket.ConsumedAt.HasValue || now >= ticket.ExpiresAt)
        {
            return Unauthorized(new ApiErrorResponse("pending_link_invalid", "绑定票据无效或已过期。"));
        }

        var login = req.Login.Trim().ToLowerInvariant();
        var user = await db.Users
            .Include(u => u.Principal)
            .FirstOrDefaultAsync(u => u.Username == login || (u.Email != null && u.Email == login), ct);

        // 密码错误时不消费票据，允许用户纠正输入后重试
        if (user?.Principal is null || string.IsNullOrWhiteSpace(user.PasswordHash) || !passwordService.Verify(user, req.Password))
        {
            return Unauthorized(new ApiErrorResponse("invalid_credentials", "本地账号或密码错误。"));
        }

        if (user.IsDisabled)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse("user_disabled", "目标本地账号已停用。"));
        }

        var alreadyBound = await db.ExternalIdentities
            .AnyAsync(x => x.Issuer == ticket.Issuer && x.Subject == ticket.Subject, ct);
        if (alreadyBound)
        {
            return Conflict(new ApiErrorResponse("identity_already_linked", "该外部身份已绑定其他账号。"));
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

        var refresh = await refreshTokenService.IssueFamilyAsync(
            user.PrincipalId,
            Request.Headers.UserAgent.FirstOrDefault(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            ct);
        var access = jwtTokenService.Issue(user.Principal, user, refresh.FamilyId);

        await tx.CommitAsync(ct);
        return Ok(new AuthSessionController.AuthSessionResponse(
            access.Token,
            access.ExpiresAt,
            refresh.Token,
            refresh.ExpiresAt,
            AuthSessionController.ToUserDto(user.Principal, user)));
    }

    [AllowAnonymous]
    [HttpPost("oidc/create-user")]
    [EndpointName("createUserFromOidc")]
    [ProducesResponseType<AuthSessionController.AuthSessionResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthSessionController.AuthSessionResponse>> CreateUserFromOidc([FromBody] CreateUserFromOidcRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Ticket) || string.IsNullOrWhiteSpace(req.Username))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "绑定票据和用户名不能为空。"));
        }

        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Kind == Noa.Atlas.Abstractions.Domain.PrincipalKind.Human, ct))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new ApiErrorResponse("setup_required", "实例尚未完成初始化，请先通过开箱引导创建首个管理员账号。"));
        }

        var now = timeProvider.GetUtcNow();
        var ticketHash = RefreshTokenService.HashOpaqueToken(req.Ticket);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var ticket = await db.PendingLinkTickets
            .FromSqlInterpolated($"SELECT * FROM issues.pending_link_tickets WHERE ticket_hash = {ticketHash} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (ticket is null || ticket.ConsumedAt.HasValue || now >= ticket.ExpiresAt)
        {
            return Unauthorized(new ApiErrorResponse("pending_link_invalid", "绑定票据无效或已过期。"));
        }

        var groups = ParseGroups(ticket.GroupsJson);
        var snapshot = await settingsService.GetSnapshotAsync(ct);
        var policy = InstanceSettingsService.EvaluateOidcCreatePolicy(snapshot, ticket.ProviderKey, groups);

        if (!policy.CanCreateUser)
        {
            var code = policy.BlockedReason?.Contains("用户组") == true
                ? "oidc_group_not_allowed"
                : "oidc_user_creation_disabled";
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new ApiErrorResponse(code, policy.BlockedReason ?? "当前实例不允许通过该 OIDC 提供方创建新账号。"));
        }

        if (policy.RequireInvite)
        {
            var inviteResult = await settingsService.TryConsumeInviteCodeAsync(req.InviteCode, ct);
            if (!inviteResult.Succeeded)
            {
                return StatusCode(
                    StatusCodes.Status403Forbidden,
                    new ApiErrorResponse("invite_code_invalid", inviteResult.ErrorMessage ?? "邀请码无效。"));
            }
        }

        if (await db.ExternalIdentities.AnyAsync(x => x.Issuer == ticket.Issuer && x.Subject == ticket.Subject, ct))
        {
            return Conflict(new ApiErrorResponse("identity_already_linked", "该外部身份已绑定其他账号。"));
        }

        var username = UserProvisioningService.NormalizeUsername(req.Username);
        if (await db.Users.AnyAsync(u => u.Username == username, ct))
        {
            return Conflict(new ApiErrorResponse("username_taken", $"用户名 '{username}' 已被使用。"));
        }

        // 留空（"" 或 null）时直接保存为 null，不悄悄回退到 ticket.Email
        var email = UserProvisioningService.NormalizeEmail(req.Email);
        if (email is not null && await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            return Conflict(new ApiErrorResponse("email_taken", $"邮箱 '{email}' 已被使用。"));
        }

        var displayName = string.IsNullOrWhiteSpace(req.DisplayName)
            ? (ticket.DisplayName ?? username)
            : req.DisplayName.Trim();

        // 绝不将首个或任何 OIDC 新建用户自动提权为超管
        var principal = await userProvisioningService.CreateHumanUserAsync(
            username,
            displayName,
            email,
            plainPassword: null,
            isInstanceAdmin: false,
            ct);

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

        var refresh = await refreshTokenService.IssueFamilyAsync(
            principal.Id,
            Request.Headers.UserAgent.FirstOrDefault(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            ct);
        var access = jwtTokenService.Issue(principal, principal.UserProfile!, refresh.FamilyId);

        await tx.CommitAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new AuthSessionController.AuthSessionResponse(
            access.Token,
            access.ExpiresAt,
            refresh.Token,
            refresh.ExpiresAt,
            AuthSessionController.ToUserDto(principal, principal.UserProfile!)));
    }

    [HttpGet("identities")]
    [EndpointName("listExternalIdentities")]
    [ProducesResponseType<ExternalIdentityListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ExternalIdentityListResponse>> ListIdentities(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var identities = await db.ExternalIdentities
            .AsNoTracking()
            .Where(x => x.PrincipalId == current.PrincipalId)
            .OrderByDescending(x => x.LinkedAt)
            .ToListAsync(ct);

        var canUnlink = current.HasPassword || identities.Count > 1;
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

        return Ok(new ExternalIdentityListResponse(current.HasPassword, items));
    }

    [HttpDelete("identities/{id:guid}")]
    [EndpointName("unlinkExternalIdentity")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UnlinkIdentity(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        // 对用户行加锁，串行化同一用户的并发解绑与无密码校验
        var user = await db.Users
            .FromSqlInterpolated($"SELECT * FROM issues.users WHERE principal_id = {current.PrincipalId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (user is null)
        {
            return NotFound(new ApiErrorResponse("user_not_found", "未找到当前用户。"));
        }

        var identities = await db.ExternalIdentities
            .Where(x => x.PrincipalId == current.PrincipalId)
            .ToListAsync(ct);

        var target = identities.FirstOrDefault(x => x.Id == id);
        if (target is null)
        {
            return NotFound(new ApiErrorResponse("identity_not_found", "未找到对应外部身份绑定。"));
        }

        if (string.IsNullOrWhiteSpace(user.PasswordHash) && identities.Count <= 1)
        {
            await tx.RollbackAsync(ct);
            return Conflict(new ApiErrorResponse(
                "cannot_unlink_last_identity",
                "当前账号未设置本地密码，不能解绑最后一个外部身份，请先设置本地密码。"));
        }

        db.ExternalIdentities.Remove(target);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    private async Task<string> CreateStateAndAuthorizeUrlAsync(
        OidcProviderConfig config,
        string flow,
        Guid? expectedPrincipalId,
        string returnUrl,
        CancellationToken ct)
    {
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
            ReturnUrl = returnUrl,
            ExpectedPrincipalId = expectedPrincipalId,
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(10)
        });
        await db.SaveChangesAsync(ct);

        var callbackUri = BuildCallbackUrl(providerKey);
        return await oidcClient.BuildAuthorizeUrlAsync(config, callbackUri, rawState, nonce, pkce.CodeChallenge, ct);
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

    private string BuildCallbackUrl(string providerKey)
    {
        return oidcClient.BuildCallbackUrl(providerKey, Request.Scheme, Request.Host.Value ?? string.Empty);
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
