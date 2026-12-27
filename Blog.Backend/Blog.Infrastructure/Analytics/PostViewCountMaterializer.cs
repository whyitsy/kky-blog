using Blog.Application.Interfaces;
using Blog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Blog.Infrastructure.Analytics
{
    /// <summary>
    /// A06/B12：把已接受的“文章打开”事件（page_view + target_type=post + 非机器人）
    /// 周期累加到 <c>Posts.ViewCount</c>，一事件只计一次。
    ///
    /// <para><b>为什么用游标列而不是每次重算总数：</b>公开计数保留了切换前的历史基线
    /// （旧 GET 自增留下的值），不能在切换时被事件总数覆盖。我们只在基线上增量累加，
    /// 并用 <c>AnalyticsEvents.ViewCountApplied</c> 标记已计入的事件，崩溃/重跑不会重复加。</para>
    ///
    /// <para><b>并发：</b>事务内先取 PostgreSQL 事务级 advisory lock，再选未计入事件并更新；
    /// 多实例同时运行时只有一个任务在处理，其余等待，避免同一批事件被加两次。
    /// 单批上限来自 <see cref="AnalyticsOptions.ViewCountMaterializerBatchSize"/>；剩余事件下一轮继续。</para>
    /// </summary>
    public sealed class PostViewCountMaterializer
    {
        // 事务级 advisory lock 的固定 key；仅本项目使用，不依赖表数据。
        private const long AdvisoryLockKey = 824207731131;

        private readonly BlogDbContext _context;
        private readonly ICacheService _cache;
        private readonly AnalyticsOptions _options;
        private readonly ILogger<PostViewCountMaterializer> _logger;

        public PostViewCountMaterializer(
            BlogDbContext context,
            ICacheService cache,
            AnalyticsOptions options,
            ILogger<PostViewCountMaterializer> logger)
        {
            _context = context;
            _cache = cache;
            _options = options;
            _logger = logger;
        }

        /// <summary>处理一批未计入的文章打开事件；返回本次已计入的事件数。</summary>
        public async Task<int> RunOnceAsync(CancellationToken cancellationToken = default)
        {
            var batchSize = Math.Max(1, _options.ViewCountMaterializerBatchSize);

            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

            // 串行化多个应用实例的物化任务。必须放在查询之前，后到的实例会重新看到最新数据。
            await _context.Database.ExecuteSqlRawAsync(
                $"SELECT pg_advisory_xact_lock({AdvisoryLockKey})", cancellationToken);

            var pending = await _context.AnalyticsEvents
                .AsNoTracking()
                .Where(e => !e.ViewCountApplied
                            && e.EventType == "page_view"
                            && e.TargetType == "post"
                            && e.TargetId != null
                            && !e.IsBot)
                .OrderBy(e => e.Id)
                .Take(batchSize)
                .Select(e => new { e.Id, TargetId = e.TargetId!.Value })
                .ToListAsync(cancellationToken);

            if (pending.Count == 0)
            {
                await transaction.CommitAsync(cancellationToken);
                return 0;
            }

            var ids = pending.Select(e => e.Id).ToList();
            var grouped = pending
                .GroupBy(e => e.TargetId)
                .Select(g => new { PostId = g.Key, Count = g.Count() })
                .ToList();

            // 标记已计入：只更新仍未标记的行，防御性避免异常路径下重复。
            await _context.AnalyticsEvents
                .Where(e => ids.Contains(e.Id) && !e.ViewCountApplied)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.ViewCountApplied, true), cancellationToken);

            var updatedPosts = 0;
            foreach (var item in grouped)
            {
                // 文章被软删/不存在时事件仍标记为已处理（避免永远循环），只是不增加可见计数。
                var affected = await _context.Posts
                    .Where(p => p.Id == item.PostId && !p.IsDeleted)
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(p => p.ViewCount, p => p.ViewCount + item.Count),
                        cancellationToken);
                if (affected > 0) updatedPosts++;
            }

            await transaction.CommitAsync(cancellationToken);

            // 缓存里保存了旧的 ViewCount（详情/列表/站点总览），提交后清相关缓存，让计数最终一致。
            if (updatedPosts > 0)
            {
                await _cache.RemoveByPrefixAsync(CacheKeys.PostsPrefix, cancellationToken);
                await _cache.RemoveAsync(CacheKeys.SiteStats, cancellationToken);
            }

            _logger.LogInformation(
                "ViewCount 物化完成：事件 {Events}，文章 {Posts}（批次上限 {BatchSize}）",
                pending.Count, updatedPosts, batchSize);

            return pending.Count;
        }
    }
}
