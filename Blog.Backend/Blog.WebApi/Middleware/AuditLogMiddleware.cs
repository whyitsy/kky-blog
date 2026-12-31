using Blog.Application.Interfaces;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace Blog.WebApi.Middleware
{
    /// <summary>
    /// 管理操作审计：认证用户成功的写请求（POST/PUT/PATCH/DELETE）写入 AuditLogs。
    /// 只记录控制器动作名、路由参数目标 Id 与 方法/路径/状态摘要，不记录请求体、query 或凭据。
    /// 记录失败不影响主请求。
    /// </summary>
    public sealed class AuditLogMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<AuditLogMiddleware> _logger;

        public AuditLogMiddleware(RequestDelegate next, ILogger<AuditLogMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        public async Task InvokeAsync(HttpContext context, ICurrentUser currentUser, IAuditLogRecorder recorder)
        {
            await _next(context);
            try
            {
                var method = context.Request.Method.ToUpperInvariant();
                if (method is not ("POST" or "PUT" or "PATCH" or "DELETE")) return;
                if (!context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)) return;
                if (context.Request.Path.StartsWithSegments("/api/internal", StringComparison.OrdinalIgnoreCase)) return;
                if (context.Response.StatusCode >= 400) return;
                if (!currentUser.IsAuthenticated || currentUser.UserId is not Guid actorId) return;

                var descriptor = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
                if (descriptor is null) return;

                var targetId = ResolveTargetId(context);
                var action = $"{descriptor.ControllerName}.{descriptor.ActionName}";
                var summary = $"{method} {context.Request.Path} -> {context.Response.StatusCode}";
                await recorder.RecordAsync(actorId, action, descriptor.ControllerName, targetId, summary, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "AuditLog 记录失败，已忽略");
            }
        }

        private static string? ResolveTargetId(HttpContext context)
        {
            foreach (var key in new[] { "id", "key", "slug", "name" })
            {
                if (context.Request.RouteValues.TryGetValue(key, out var value) && value is not null)
                {
                    var text = Convert.ToString(value);
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
            }
            return null;
        }
    }
}
