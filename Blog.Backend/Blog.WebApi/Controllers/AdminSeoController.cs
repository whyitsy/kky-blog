using Blog.Application.Common;
using Blog.Application.Services.Seo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Blog.WebApi.Controllers
{
    /// <summary>管理端 SEO 维护接口（AdminOnly）</summary>
    [ApiController]
    [Route("api/admin/seo")]
    [Authorize(Policy = "AdminOnly")]
    public class AdminSeoController : ControllerBase
    {
        private readonly ISeoBackfillService _backfill;

        public AdminSeoController(ISeoBackfillService backfill)
        {
            _backfill = backfill;
        }

        /// <summary>
        /// 用 DeepSeek 替换仍是 fallback 形态（post-xxxxxxxxxxxx 等）的存量 Post/Category/Tag slug。
        ///
        /// <para>返回各类型更新数与剩余量；<paramref name="limit"/> 是**每类**本次最多处理的条数
        /// （默认 50，最大 200），大存量可重复调用直到 remaining 为 0。</para>
        ///
        /// <para>缺 DeepSeek:ApiKey 或任一生成失败时返回明确错误（4002），不会伪装成功；
        /// 失败时本次不落库。人工设置过的 slug 永远不会被改动。</para>
        ///
        /// <para><b>执行时机</b>：应在公开 SSR/前端链接切换到 <c>/post/{slug}</c> 之前执行完，
        /// 避免占位 slug 被搜索引擎收录后再变更（旧 slug 不做 301/SlugHistory）。</para>
        /// </summary>
        [HttpPost("backfill-slugs")]
        public async Task<ApiResponse<SlugBackfillResultDto>> BackfillSlugs(
            [FromQuery] int limit = SeoBackfillService.DefaultLimit,
            CancellationToken cancellationToken = default)
        {
            var result = await _backfill.BackfillSlugsAsync(limit, cancellationToken);
            return ApiResponse<SlugBackfillResultDto>.Ok(result);
        }
    }
}
