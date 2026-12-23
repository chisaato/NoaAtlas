namespace Noa.Atlas.Modules.Issues.Features.Common;

// 统一错误响应 DTO，与既有前端的 { code, error } JSON 结构 100% 兼容
public sealed record ApiErrorResponse(string Code, string Error);
