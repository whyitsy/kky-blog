using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;
using Blog.Application.Services.Seo;
using Blog.Domain.Entities;
using Blog.Domain.IRepository;
using PostEntity = Blog.Domain.Entities.Post;
using TagEntity = Blog.Domain.Entities.Tag;
using CollectionEntity = Blog.Domain.Entities.Collection;

namespace Blog.Application.Services.Post
{
    public class PostService : IPostService
    {
        private static readonly TimeSpan ListCacheTtl = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan DetailCacheTtl = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan ArchiveCacheTtl = TimeSpan.FromMinutes(30);
        private const int ArchiveDefaultPageSize = 6;
        private const int ArchiveMaxPageSize = 24;

        private readonly IPostQueryRepository _postQuery;
        private readonly IPostRepository _posts;
        private readonly ITagRepository _tags;
        private readonly ICategoryRepository _categories;
        private readonly IAuthorRepository _authors;
        private readonly ICollectionRepository _collections;
        private readonly IUnitOfWork _uow;
        private readonly ICacheService _cache;
        private readonly ICurrentUser _currentUser;
        private readonly ISlugGenerator _slugGenerator;

        public PostService(
            IPostQueryRepository postQuery,
            IPostRepository posts,
            ITagRepository tags,
            ICategoryRepository categories,
            IAuthorRepository authors,
            ICollectionRepository collections,
            IUnitOfWork uow,
            ICacheService cache,
            ICurrentUser currentUser,
            ISlugGenerator slugGenerator)
        {
            _postQuery = postQuery;
            _posts = posts;
            _tags = tags;
            _categories = categories;
            _authors = authors;
            _collections = collections;
            _uow = uow;
            _cache = cache;
            _currentUser = currentUser;
            _slugGenerator = slugGenerator;
        }

        public Task<PagedResult<PostCardDto>> GetPagedAsync(PostQueryRequest query, CancellationToken cancellationToken = default)
        {
            var normalized = Normalize(query);

            // 管理端：Author 角色只能看到自己的草稿/文章；Admin 可见全部。
            // 这是「草稿权限保护」的关键一环 —— 仅靠端点鉴权不够，必须过滤数据。
            if (normalized.IncludeUnpublished && !_currentUser.IsAdmin)
            {
                // 非管理员读「含草稿」列表时，强制限定为**自己创建的**（账号维度）
                if (!_currentUser.IsAuthenticated || _currentUser.UserId is null)
                    throw new BusinessException("无权查看未发布内容", ErrorCodes.Forbidden);

                normalized = normalized with { OwnedByUserId = _currentUser.UserId };
            }

            // 作者工作区：显式只看自己的
            if (normalized.OwnedByUserId.HasValue && !_currentUser.IsAdmin &&
                normalized.OwnedByUserId != _currentUser.UserId)
            {
                throw new BusinessException("无权查看他人的文章", ErrorCodes.Forbidden);
            }

            return _cache.GetOrCreateAsync(
                CacheKeys.PostList(normalized),
                ct => _postQuery.GetPagedAsync(normalized, ct),
                ListCacheTtl,
                cacheNull: true,
                cancellationToken)!;
        }

        /// <summary>
        /// 详情（只读）。A06/B12 裁定后，公开读取不再在 GET 时自增 ViewCount：
        /// 浏览计数由埋点事件经 <c>PostViewCountMaterializer</c> 周期物化，避免刷新/爬虫直接污染计数。
        /// </summary>
        public Task<PostDetailDto?> GetDetailAsync(Guid id, CancellationToken cancellationToken = default) =>
            GetDetailInternalAsync(id, cancellationToken);

        /// <summary>
        /// 详情（只读）：管理端/编辑页取数据用；与 GetDetailAsync 当前行为一致，保留独立语义。
        /// </summary>
        public Task<PostDetailDto?> GetDetailReadonlyAsync(Guid id, CancellationToken cancellationToken = default) =>
            GetDetailInternalAsync(id, cancellationToken);

        /// <summary>
        /// 按 slug 取详情（**公开只读、不计数**）：供 SSR/爬虫/公开页读取。
        /// 与 <see cref="GetDetailAsync"/> 的差异：
        ///   - 不增加 ViewCount，也不写任何分析事件；
        ///   - 只返回已发布文章（草稿/不存在统一返回 null → 对外 404，不暴露存在性）；
        ///   - 独立缓存键（<see cref="CacheKeys.PostDetailBySlug"/>），随文章变更一起失效。
        /// </summary>
        public async Task<PostDetailDto?> GetDetailBySlugAsync(string slug, CancellationToken cancellationToken = default)
        {
            var normalized = SlugRules.Normalize(slug);
            if (!SlugRules.IsValid(normalized)) return null;

            var detail = await _cache.GetOrCreateAsync(
                CacheKeys.PostDetailBySlug(normalized),
                ct => _postQuery.GetDetailBySlugAsync(normalized, ct),
                DetailCacheTtl,
                cacheNull: false,
                cancellationToken);

            // 查询侧已过滤 PublishedAt != null；这里再守一道，避免未来查询改动导致草稿泄漏。
            return detail is { PublishedAt: not null } ? detail : null;
        }

        private async Task<PostDetailDto?> GetDetailInternalAsync(Guid id, CancellationToken cancellationToken)
        {
            var detail = await _cache.GetOrCreateAsync(
                CacheKeys.PostDetail(id),
                ct => _postQuery.GetDetailAsync(id, ct),
                DetailCacheTtl,
                cacheNull: false, // 详情不存在不写哨兵，避免新建后立即读到空
                cancellationToken);

            if (detail is null) return null;

            // 未发布的文章只有作者本人与管理员可读（草稿保护）
            if (!detail.PublishedAt.HasValue && !CanReadUnpublished(detail))
                throw new BusinessException("文章不存在", ErrorCodes.NotFound);

            // 注意：这里**不再**自增 ViewCount。旧行为会让每个 GET（含爬虫/刷新/SSR 预取）
            // 都污染计数，且与事件口径冲突。A06：切换日前的值保留为历史基线；
            // 之后的“文章打开”由 AnalyticsEvents 经 PostViewCountMaterializer 周期累加。
            return detail;
        }

        public async Task<List<ArchiveGroupDto>> GetArchivesAsync(CancellationToken cancellationToken = default)
        {
            var archives = await _cache.GetOrCreateAsync(
                CacheKeys.PostArchives,
                ct => _postQuery.GetArchivesAsync(ct),
                ArchiveCacheTtl,
                cacheNull: true,
                cancellationToken);

            return archives ?? [];
        }

        public Task<ArchivePageDto> GetArchivesPagedAsync(int page, int pageSize, CancellationToken cancellationToken = default)
        {
            var normalizedPage = page < 1 ? 1 : page;
            // 归档分页 pageSize：默认 6，最小 1，最大 24；< 1 按缺省处理，超过上限取上限。
            var normalizedPageSize = pageSize < 1
                ? ArchiveDefaultPageSize
                : pageSize > ArchiveMaxPageSize ? ArchiveMaxPageSize : pageSize;

            // 不做缓存：分组计数已下推到数据库按月聚合、仅取当前页文章；
            // 不新增缓存键，文章发布/下线/删除后不会读到旧的归档分页结果。
            return _postQuery.GetArchivesPagedAsync(normalizedPage, normalizedPageSize, cancellationToken);
        }

        public async Task<PostDetailDto> CreateAsync(CreatePostRequest request, CancellationToken cancellationToken = default)
        {
            ValidateInput(request.Title, request.Content, request.Summary, request.SeoTitle, request.MetaDescription);

            // 未登录不允许创建（无认证时角色为 null）
            if (!_currentUser.IsAuthenticated)
                throw new BusinessException("未登录", ErrorCodes.Unauthorized);

            var authorId = await ResolveAuthorIdAsync(request.AuthorId, cancellationToken);

            if (request.CategoryId.HasValue &&
                await _categories.GetByIdAsync(request.CategoryId.Value, cancellationToken) is null)
            {
                throw new BusinessException("分类不存在", ErrorCodes.NotFound);
            }

            var post = new PostEntity(
                request.Title,
                request.Content,
                request.Summary,
                authorId,
                request.CategoryId,
                // 封面只接受本站上传的地址（同头像，详见 MediaPath 的说明）
                MediaPath.Validate(request.CoverImage, "封面"),
                createdByUserId: _currentUser.UserId,
                publishNow: request.Publish,
                seoTitle: SlugRules.NormalizeOptional(request.SeoTitle),
                metaDescription: SlugRules.NormalizeOptional(request.MetaDescription),
                ogImage: NormalizeOgImage(request.OgImage));

            // slug：显式传入 → 校验+冲突 4003；留空 → DeepSeek 生成，失败回退 post-{Id前12位hex}
            var slug = await ResolveCreateSlugAsync(request.Slug, request.Title, post.Id, cancellationToken);
            post.UpdateSlug(slug);

            await ApplyTagsAsync(post, request.TagIds, cancellationToken);
            await ApplyCollectionsAsync(post, request.CollectionIds, cancellationToken);

            await _posts.AddAsync(post, cancellationToken);
            await _uow.SaveChangesAsync(cancellationToken);
            await InvalidatePostCachesAsync(cancellationToken);

            return await LoadDetailOrThrowAsync(post.Id, cancellationToken);
        }

        public async Task<PostDetailDto> UpdateAsync(Guid id, UpdatePostRequest request, CancellationToken cancellationToken = default)
        {
            ValidateInput(request.Title, request.Content, request.Summary, request.SeoTitle, request.MetaDescription);

            var post = await _posts.GetByIdAsync(id, cancellationToken)
                ?? throw new BusinessException("文章不存在", ErrorCodes.NotFound);

            EnsureCanManage(post);

            // 乐观锁：以客户端版本号为基准，UPDATE ... WHERE "Version" = @expected
            _posts.ApplyOptimisticVersion(post, ValidateVersion(request.Version));

            var slug = await ResolveUpdateSlugAsync(post, request.Slug, request.Title, cancellationToken);

            // SEO 字段：null = 保留原值（不让旧管理端调用清空 SEO）；空字符串 = 清空
            var seoTitle = request.SeoTitle is null ? post.SeoTitle : SlugRules.NormalizeOptional(request.SeoTitle);
            var metaDescription = request.MetaDescription is null
                ? post.MetaDescription
                : SlugRules.NormalizeOptional(request.MetaDescription);
            var ogImage = request.OgImage is null ? post.OgImage : NormalizeOgImage(request.OgImage);

            post.Update(
                request.Title,
                request.Content,
                request.Summary,
                request.CategoryId,
                MediaPath.Validate(request.CoverImage, "封面"),
                slug,
                seoTitle,
                metaDescription,
                ogImage);
            await ApplyTagsAsync(post, request.TagIds, cancellationToken);
            await ApplyCollectionsAsync(post, request.CollectionIds, cancellationToken);

            await _uow.SaveChangesAsync(cancellationToken);
            await InvalidatePostCachesAsync(cancellationToken);

            return await LoadDetailOrThrowAsync(id, cancellationToken);
        }

        public async Task DeleteAsync(Guid id, int version, CancellationToken cancellationToken = default)
        {
            var post = await _posts.GetByIdAsync(id, cancellationToken)
                ?? throw new BusinessException("文章不存在", ErrorCodes.NotFound);

            EnsureCanManage(post);
            _posts.ApplyOptimisticVersion(post, ValidateVersion(version));

            _posts.Remove(post);
            await _uow.SaveChangesAsync(cancellationToken);
            await InvalidatePostCachesAsync(cancellationToken);
        }

        public async Task<PostDetailDto> PublishAsync(Guid id, int version, bool publish, CancellationToken cancellationToken = default)
        {
            var post = await _posts.GetByIdAsync(id, cancellationToken)
                ?? throw new BusinessException("文章不存在", ErrorCodes.NotFound);

            EnsureCanManage(post);
            _posts.ApplyOptimisticVersion(post, ValidateVersion(version));

            if (publish) post.Publish(); else post.Unpublish();

            await _uow.SaveChangesAsync(cancellationToken);
            await InvalidatePostCachesAsync(cancellationToken);

            return await LoadDetailOrThrowAsync(id, cancellationToken);
        }

        // ---------------------------------------------------------------- 权限

        /// <summary>
        /// 归属校验：管理员可操作全部；作者只能操作**自己创建的**文章。
        ///
        /// 归属判断只认 <c>CreatedByUserId</c>（创建这篇文章的**账号**），不能认 AuthorId。
        /// 原因：`Author` 是内容层的“署名对象”，多个作者账号可能被管理员关联到同一个 Author
        /// （例如同一人开两个账号，或管理员图省事复用了同一个 Author）。
        /// 若用 AuthorId 判断，这些账号之间就可以互相改/删对方的文章，形成越权。
        ///
        /// 必须放在服务层：要先查到实体才知道归属，光靠 [Authorize] 无法覆盖。
        /// </summary>
        private void EnsureCanManage(PostEntity post)
        {
            if (_currentUser.IsAdmin) return;

            if (!_currentUser.IsAuthenticated)
                throw new BusinessException("未登录", ErrorCodes.Unauthorized);

            var isOwner = post.CreatedByUserId.HasValue && post.CreatedByUserId == _currentUser.UserId;

            if (!isOwner)
                throw new BusinessException("无权操作他人的文章", ErrorCodes.Forbidden);
        }

        /// <summary>
        /// 能否读取未发布文章（草稿）：**必须已认证**，且为管理员或**创建者账号**。
        ///
        /// <para><b>为什么要显式写 <c>IsAuthenticated</c>（问题 6）：</b></para>
        /// 之前的写法是 <c>IsAdmin || (CreatedByUserId.HasValue &amp;&amp; CreatedByUserId == UserId)</c>。
        /// 未认证时 <c>UserId</c> 为 null，<c>Guid? == null</c> 求值为 false，所以它**碰巧**也拦住了匿名 ——
        /// 但这是「靠 null 比较的巧合」而不是「靠意图」，读代码的人无法一眼确认，
        /// 重构时（例如把比较改成 <c>Equals</c>、或给 UserId 一个默认值）会无声地失效。
        /// 这里把前提写成显式条件，让意图可读、可被测试守住。
        ///
        /// 与 <see cref="EnsureCanManage"/> 同理，只认 CreatedByUserId（账号维度），不认 AuthorId。
        /// 注意：不可读时对外表现为 404（而不是 403），避免通过状态码探测草稿是否存在。
        /// </summary>
        private bool CanReadUnpublished(PostDetailDto detail) =>
            _currentUser.IsAuthenticated
            && (detail.CreatedByUserId.HasValue && detail.CreatedByUserId == _currentUser.UserId
                || _currentUser.IsAdmin);

        private static int ValidateVersion(int version)
        {
            if (version < 1)
                throw new BusinessException("缺少合法的版本号，无法进行并发控制", ErrorCodes.InvalidArgument);
            return version;
        }

        // ---------------------------------------------------------------- 关联同步

        private async Task ApplyTagsAsync(PostEntity post, List<Guid>? tagIds, CancellationToken cancellationToken)
        {
            var ids = (tagIds ?? []).Distinct().ToList();
            var tags = ids.Count == 0 ? new List<TagEntity>() : await _tags.GetByIdsAsync(ids, cancellationToken);

            if (tags.Count != ids.Count)
                throw new BusinessException("存在不合法的标签 id", ErrorCodes.InvalidArgument);

            // 增量同步多对多关系：只移除取消关联的、只添加新增的，
            // 避免整体替换导致 PostTag 连接行重复插入（主键冲突）
            foreach (var existing in post.Tags.Where(t => !ids.Contains(t.Id)).ToList())
                post.Tags.Remove(existing);

            var existingIds = post.Tags.Select(t => t.Id).ToHashSet();
            foreach (var tag in tags.Where(t => !existingIds.Contains(t.Id)))
                post.Tags.Add(tag);
        }

        /// <summary>同步文章与专栏的关联（多对多，带专栏内排序）</summary>
        private async Task ApplyCollectionsAsync(PostEntity post, List<Guid>? collectionIds, CancellationToken cancellationToken)
        {
            // null 表示「本次不改动专栏关联」；空数组表示「清空关联」
            if (collectionIds is null) return;

            var ids = collectionIds.Distinct().ToList();
            var collections = ids.Count == 0
                ? new List<CollectionEntity>()
                : await _collections.GetByIdsAsync(ids, cancellationToken);

            if (collections.Count != ids.Count)
                throw new BusinessException("存在不合法的专栏 id", ErrorCodes.InvalidArgument);

            foreach (var link in post.CollectionLinks.Where(l => !ids.Contains(l.CollectionId)).ToList())
                post.CollectionLinks.Remove(link);

            var existing = post.CollectionLinks.Select(l => l.CollectionId).ToHashSet();
            foreach (var collection in collections.Where(c => !existing.Contains(c.Id)))
            {
                post.CollectionLinks.Add(new PostCollection
                {
                    PostId = post.Id,
                    CollectionId = collection.Id,
                    SortOrder = post.CollectionLinks.Count,
                });
            }
        }

        private async Task<PostDetailDto> LoadDetailOrThrowAsync(Guid id, CancellationToken cancellationToken)
        {
            // 写入后立即失效缓存，直接读库保证拿到最新数据
            await _cache.RemoveAsync(CacheKeys.PostDetail(id), cancellationToken);
            return await _postQuery.GetDetailAsync(id, cancellationToken)
                ?? throw new BusinessException("文章不存在", ErrorCodes.NotFound);
        }

        /// <summary>
        /// 解析署名作者：
        ///   1. 管理员可显式指定 AuthorId
        ///   2. 作者身份登录时强制用自己关联的 Author（不能冒名）
        ///   3. 回退到库中首个作者，保持「无账号体系的既有数据」仍可工作
        /// </summary>
        private async Task<Guid?> ResolveAuthorIdAsync(Guid? requested, CancellationToken cancellationToken)
        {
            if (_currentUser.IsAdmin && requested.HasValue)
            {
                if (await _authors.GetByIdAsync(requested.Value, cancellationToken) is null)
                    throw new BusinessException("指定的作者不存在", ErrorCodes.InvalidArgument);
                return requested.Value;
            }

            if (!_currentUser.IsAdmin)
            {
                if (_currentUser.AuthorId.HasValue)
                    return _currentUser.AuthorId;

                // 作者账号未关联 Author：回退首个作者，避免直接失败
            }

            var authors = await _authors.QueryByConditionAsync(a => true, cancellationToken);
            return authors.FirstOrDefault()?.Id;
        }

        private Task InvalidatePostCachesAsync(CancellationToken cancellationToken)
        {
            // 文章变更影响所有列表/详情/归档、sitemap/RSS 与统计缓存
            return Task.WhenAll(
                _cache.RemoveByPrefixAsync(CacheKeys.PostsPrefix, cancellationToken),
                _cache.RemoveByPrefixAsync(CacheKeys.SeoPrefix, cancellationToken),
                _cache.RemoveAsync(CacheKeys.SiteStats, cancellationToken));
        }

        private static PostQueryRequest Normalize(PostQueryRequest query)
        {
            var page = query.Page < 1 ? 1 : query.Page;
            // 管理端 IncludeUnpublished 时允许更大分页；公网首页限制 50
            var maxSize = query.IncludeUnpublished ? 100 : 50;
            int pageSize;
            if (query.PageSize < 1 || query.PageSize > maxSize) pageSize = 12;
            else pageSize = query.PageSize;
            var keyword = string.IsNullOrWhiteSpace(query.Keyword) ? null : query.Keyword.Trim();

            return query with { Page = page, PageSize = pageSize, Keyword = keyword };
        }

        /// <summary>
        /// 写文章时的入参校验。
        ///
        /// <para>⚠️ <b>摘要长度以前漏在这里</b>：
        /// 数据库有 <c>varchar(120)</c> 约束，但应用层不校验、前端也没有 <c>maxlength</c>，
        /// 于是超长时一路穿到数据库，抛 <c>DbUpdateException</c>，
        /// 用户看到的是「服务器内部错误」而不是「摘要太长了」。</para>
        /// </summary>
        private static void ValidateInput(string title, string content, string? summary,
            string? seoTitle = null, string? metaDescription = null)
        {
            if (string.IsNullOrWhiteSpace(title))
                throw new BusinessException("标题不能为空", ErrorCodes.InvalidArgument);
            FieldLimits.EnsureLength(title, FieldLimits.PostTitle, "标题");

            if (string.IsNullOrWhiteSpace(content))
                throw new BusinessException("内容不能为空", ErrorCodes.InvalidArgument);

            FieldLimits.EnsureLength(summary, FieldLimits.PostSummary, "摘要");
            FieldLimits.EnsureLength(seoTitle, FieldLimits.PostSeoTitle, "SEO 标题");
            FieldLimits.EnsureLength(metaDescription, FieldLimits.PostMetaDescription, "Meta 描述");
        }

        /// <summary>
        /// OG 图：只允许本站媒体地址（复用 MediaPath 白名单）；空值归一化为 null。
        /// 写入前校验，非法即 4001。
        /// </summary>
        private static string? NormalizeOgImage(string? ogImage)
        {
            if (string.IsNullOrWhiteSpace(ogImage)) return null;
            return MediaPath.Validate(ogImage, "OG 图");
        }

        /// <summary>创建时的 slug：显式 → 校验/唯一；留空 → 自动生成（DeepSeek → fallback）</summary>
        private async Task<string> ResolveCreateSlugAsync(string? requestedSlug, string title, Guid postId,
            CancellationToken cancellationToken)
        {
            if (!string.IsNullOrWhiteSpace(requestedSlug))
            {
                return await SlugResolver.ResolveExplicitAsync(
                    requestedSlug,
                    "文章 slug",
                    candidate => _posts.ExistsBySlugAsync(candidate, excludeId: null, cancellationToken),
                    cancellationToken);
            }

            return await SlugResolver.GenerateAsync(
                _slugGenerator,
                SlugEntityKind.Post,
                title,
                SlugRules.PostFallbackPrefix,
                postId,
                candidate => _posts.ExistsBySlugAsync(candidate, excludeId: null, cancellationToken),
                cancellationToken);
        }

        /// <summary>
        /// 更新时的 slug：null/空白 → 保留原 slug（不自动改写已有地址）；
        /// 显式传入 → 校验，若与原值不同则检查冲突（4003）。
        /// </summary>
        private async Task<string> ResolveUpdateSlugAsync(PostEntity post, string? requestedSlug, string title,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(requestedSlug))
            {
                if (!string.IsNullOrWhiteSpace(post.Slug)) return post.Slug;

                // 兼容极端情况（历史/异常数据 slug 为空）：补一个，不阻塞保存
                return await SlugResolver.GenerateAsync(
                    _slugGenerator,
                    SlugEntityKind.Post,
                    title,
                    SlugRules.PostFallbackPrefix,
                    post.Id,
                    candidate => _posts.ExistsBySlugAsync(candidate, excludeId: post.Id, cancellationToken),
                    cancellationToken);
            }

            var normalized = SlugRules.ValidateExplicit(requestedSlug, "文章 slug");
            if (string.Equals(normalized, post.Slug, StringComparison.Ordinal)) return post.Slug;

            return await SlugResolver.ResolveExplicitAsync(
                normalized,
                "文章 slug",
                candidate => _posts.ExistsBySlugAsync(candidate, excludeId: post.Id, cancellationToken),
                cancellationToken);
        }
    }
}
