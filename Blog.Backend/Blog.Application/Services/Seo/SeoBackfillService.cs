using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;
using Blog.Domain.IRepository;

namespace Blog.Application.Services.Seo
{
    /// <summary>
    /// 管理端受控的 slug 回填（只处理 fallback 形态的存量 slug）。
    ///
    /// <para><b>策略</b></para>
    /// <list type="bullet">
    ///   <item>缺 DeepSeek Key 时**直接报错**（4002），不伪装成功；</item>
    ///   <item>任一条生成失败即中止且**不保存任何改动**（先全部生成、校验，再统一落库），
    ///         避免出现「一半已换、一半还是占位」却报告成功的状态；</item>
    ///   <item>每类（Post/Category/Tag）本次最多处理 <c>limit</c> 条（上限 200），返回剩余量，
    ///         便于大存量分批执行；</item>
    ///   <item>只替换 <see cref="SlugRules.IsFallback"/> 为 true 的 slug；人工设置过的 slug 不动。</item>
    /// </list>
    /// </summary>
    public sealed class SeoBackfillService : ISeoBackfillService
    {
        public const int DefaultLimit = 50;
        public const int MaxLimit = 200;

        private readonly IPostQueryRepository _postQuery;
        private readonly ICategoryQueryRepository _categoryQuery;
        private readonly ITagQueryRepository _tagQuery;
        private readonly IPostRepository _posts;
        private readonly ICategoryRepository _categories;
        private readonly ITagRepository _tags;
        private readonly ISlugGenerator _slugGenerator;
        private readonly IUnitOfWork _uow;
        private readonly ICacheService _cache;

        public SeoBackfillService(
            IPostQueryRepository postQuery,
            ICategoryQueryRepository categoryQuery,
            ITagQueryRepository tagQuery,
            IPostRepository posts,
            ICategoryRepository categories,
            ITagRepository tags,
            ISlugGenerator slugGenerator,
            IUnitOfWork uow,
            ICacheService cache)
        {
            _postQuery = postQuery;
            _categoryQuery = categoryQuery;
            _tagQuery = tagQuery;
            _posts = posts;
            _categories = categories;
            _tags = tags;
            _slugGenerator = slugGenerator;
            _uow = uow;
            _cache = cache;
        }

        public async Task<SlugBackfillResultDto> BackfillSlugsAsync(int limit = DefaultLimit,
            CancellationToken cancellationToken = default)
        {
            if (limit < 1)
                throw new BusinessException("limit 必须是大于 0 的整数", ErrorCodes.InvalidArgument);

            var effectiveLimit = Math.Min(limit, MaxLimit);

            if (!_slugGenerator.IsConfigured)
                throw new BusinessException(
                    "未配置 DeepSeek API Key（DeepSeek:ApiKey），无法执行 slug 回填",
                    ErrorCodes.BusinessRule);

            var postCandidates = (await _postQuery.GetSlugBackfillCandidatesAsync(cancellationToken))
                .Where(c => SlugRules.IsFallback(c.Slug, SlugRules.PostFallbackPrefix))
                .ToList();
            var categoryCandidates = (await _categoryQuery.GetSlugBackfillCandidatesAsync(cancellationToken))
                .Where(c => SlugRules.IsFallback(c.Slug, SlugRules.CategoryFallbackPrefix))
                .ToList();
            var tagCandidates = (await _tagQuery.GetSlugBackfillCandidatesAsync(cancellationToken))
                .Where(c => SlugRules.IsFallback(c.Slug, SlugRules.TagFallbackPrefix))
                .ToList();

            // 1) 先全部生成并校验（不落库）；任一条失败直接抛错，保持数据原样
            var postPlan = await BuildPlanAsync(
                SlugEntityKind.Post, postCandidates, effectiveLimit,
                SlugRules.PostFallbackPrefix,
                (candidate, slug) => _posts.ExistsBySlugAsync(slug, candidate.Id, cancellationToken),
                cancellationToken);
            var categoryPlan = await BuildPlanAsync(
                SlugEntityKind.Category, categoryCandidates, effectiveLimit,
                SlugRules.CategoryFallbackPrefix,
                (candidate, slug) => _categories.ExistsBySlugAsync(slug, candidate.Id, cancellationToken),
                cancellationToken);
            var tagPlan = await BuildPlanAsync(
                SlugEntityKind.Tag, tagCandidates, effectiveLimit,
                SlugRules.TagFallbackPrefix,
                (candidate, slug) => _tags.ExistsBySlugAsync(slug, candidate.Id, cancellationToken),
                cancellationToken);

            // 2) 统一应用并一次保存（单次 SaveChanges 即隐式事务）
            var postsUpdated = await ApplyPostPlanAsync(postPlan, cancellationToken);
            var categoriesUpdated = await ApplyCategoryPlanAsync(categoryPlan, cancellationToken);
            var tagsUpdated = await ApplyTagPlanAsync(tagPlan, cancellationToken);
            var totalUpdated = postsUpdated + categoriesUpdated + tagsUpdated;

            if (totalUpdated > 0)
            {
                await _uow.SaveChangesAsync(cancellationToken);
                await Task.WhenAll(
                    _cache.RemoveByPrefixAsync(CacheKeys.PostsPrefix, cancellationToken),
                    _cache.RemoveAsync(CacheKeys.Categories, cancellationToken),
                    _cache.RemoveAsync(CacheKeys.Tags, cancellationToken),
                    _cache.RemoveByPrefixAsync(CacheKeys.SeoPrefix, cancellationToken));
            }

            var postsRemaining = Math.Max(0, postCandidates.Count - Math.Min(effectiveLimit, postCandidates.Count));
            var categoriesRemaining = Math.Max(0, categoryCandidates.Count - Math.Min(effectiveLimit, categoryCandidates.Count));
            var tagsRemaining = Math.Max(0, tagCandidates.Count - Math.Min(effectiveLimit, tagCandidates.Count));

            return new SlugBackfillResultDto(
                postsUpdated,
                categoriesUpdated,
                tagsUpdated,
                totalUpdated,
                postsRemaining,
                categoriesRemaining,
                tagsRemaining,
                postsRemaining + categoriesRemaining + tagsRemaining,
                effectiveLimit);
        }

        // ---------------------------------------------------------------- 计划

        private async Task<List<(Guid Id, string NewSlug)>> BuildPlanAsync(
            SlugEntityKind kind,
            List<SlugBackfillCandidate> candidates,
            int limit,
            string fallbackPrefix,
            Func<SlugBackfillCandidate, string, Task<bool>> existsInDatabase,
            CancellationToken cancellationToken)
        {
            var plan = new List<(Guid Id, string NewSlug)>();
            var reserved = new HashSet<string>(StringComparer.Ordinal);

            foreach (var candidate in candidates.Take(limit))
            {
                var result = await _slugGenerator.GenerateAsync(kind, candidate.Title, cancellationToken);
                if (!result.Succeeded || string.IsNullOrWhiteSpace(result.Slug))
                {
                    var reason = string.IsNullOrWhiteSpace(result.Error) ? result.Failure.ToString() : result.Error;
                    throw new BusinessException(
                        $"DeepSeek 生成 slug 失败（{reason}），已取消本次回填", ErrorCodes.BusinessRule);
                }

                var normalized = SlugRules.Normalize(result.Slug);
                if (!SlugRules.IsValid(normalized) || SlugRules.IsFallback(normalized, fallbackPrefix))
                {
                    throw new BusinessException(
                        "DeepSeek 返回的 slug 不符合规范（或仍是 fallback 形态），已取消本次回填",
                        ErrorCodes.BusinessRule);
                }

                var unique = await SlugRules.EnsureUniqueAsync(
                    normalized,
                    async slug => reserved.Contains(slug) || await existsInDatabase(candidate, slug),
                    cancellationToken);
                reserved.Add(unique);

                if (!string.Equals(unique, candidate.Slug, StringComparison.Ordinal))
                    plan.Add((candidate.Id, unique));
            }

            return plan;
        }

        // ---------------------------------------------------------------- 落库

        private async Task<int> ApplyPostPlanAsync(List<(Guid Id, string NewSlug)> plan,
            CancellationToken cancellationToken)
        {
            var updated = 0;
            foreach (var (id, newSlug) in plan)
            {
                var post = await _posts.GetByIdAsync(id, cancellationToken);
                if (post is null) continue;
                // 生成与落库之间若 slug 已被人工改掉，则不覆盖（只替换 fallback 形态）
                if (!SlugRules.IsFallback(post.Slug, SlugRules.PostFallbackPrefix)) continue;

                _posts.ApplyOptimisticVersion(post, post.Version);
                post.UpdateSlug(newSlug);
                updated++;
            }
            return updated;
        }

        private async Task<int> ApplyCategoryPlanAsync(List<(Guid Id, string NewSlug)> plan,
            CancellationToken cancellationToken)
        {
            var updated = 0;
            foreach (var (id, newSlug) in plan)
            {
                var category = await _categories.GetByIdAsync(id, cancellationToken);
                if (category is null) continue;
                if (!SlugRules.IsFallback(category.Slug, SlugRules.CategoryFallbackPrefix)) continue;

                _categories.ApplyOptimisticVersion(category, category.Version);
                category.UpdateSlug(newSlug);
                updated++;
            }
            return updated;
        }

        private async Task<int> ApplyTagPlanAsync(List<(Guid Id, string NewSlug)> plan,
            CancellationToken cancellationToken)
        {
            var updated = 0;
            foreach (var (id, newSlug) in plan)
            {
                var tag = await _tags.GetByIdAsync(id, cancellationToken);
                if (tag is null) continue;
                if (!SlugRules.IsFallback(tag.Slug, SlugRules.TagFallbackPrefix)) continue;

                _tags.ApplyOptimisticVersion(tag, tag.Version);
                tag.UpdateSlug(newSlug);
                updated++;
            }
            return updated;
        }
    }
}
