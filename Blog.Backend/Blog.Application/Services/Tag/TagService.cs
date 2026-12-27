using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;
using Blog.Application.Services.Seo;
using Blog.Domain.Entities;
using Blog.Domain.IRepository;
using TagEntity = Blog.Domain.Entities.Tag;

namespace Blog.Application.Services.Tag
{
    public class TagService : ITagService
    {
        private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(30);

        private readonly ITagRepository _tags;
        private readonly ITagQueryRepository _tagQuery;
        private readonly IUnitOfWork _uow;
        private readonly ICacheService _cache;
        private readonly ISlugGenerator _slugGenerator;

        public TagService(
            ITagRepository tags,
            ITagQueryRepository tagQuery,
            IUnitOfWork uow,
            ICacheService cache,
            ISlugGenerator slugGenerator)
        {
            _tags = tags;
            _tagQuery = tagQuery;
            _uow = uow;
            _cache = cache;
            _slugGenerator = slugGenerator;
        }

        public async Task<List<TagDto>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            var items = await _cache.GetOrCreateAsync(
                CacheKeys.Tags,
                ct => _tagQuery.GetAllWithPostCountAsync(ct),
                CacheTtl,
                cacheNull: true,
                cancellationToken);

            return items ?? [];
        }

        public Task<TagDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
        {
            var normalized = SlugRules.Normalize(slug);
            if (!SlugRules.IsValid(normalized)) return Task.FromResult<TagDto?>(null);
            return _tagQuery.GetBySlugAsync(normalized, cancellationToken);
        }

        public async Task<TagDto> CreateAsync(CreateTagRequest request, CancellationToken cancellationToken = default)
        {
            ValidateName(request.Name);

            if (await _tags.ExistsByNameAsync(request.Name, cancellationToken: cancellationToken))
                throw new BusinessException($"标签「{request.Name}」已存在", ErrorCodes.BusinessRule);

            var tag = new TagEntity(request.Name);
            // slug：显式传入 → 校验/冲突 4003；留空 → DeepSeek 生成，失败回退 tag-{Id前12位hex}
            var slug = await ResolveCreateSlugAsync(request.Slug, request.Name, tag.Id, cancellationToken);
            tag.UpdateSlug(slug);

            await _tags.AddAsync(tag, cancellationToken);
            await _uow.SaveChangesAsync(cancellationToken);
            await InvalidateAsync(cancellationToken);

            return new TagDto(tag.Id, tag.Name, tag.Slug, 0, tag.Version);
        }

        public async Task<TagDto> UpdateAsync(Guid id, UpdateTagRequest request, CancellationToken cancellationToken = default)
        {
            ValidateName(request.Name);

            var tag = await _tags.GetByIdAsync(id, cancellationToken)
                ?? throw new BusinessException("标签不存在", ErrorCodes.NotFound);

            _tags.ApplyOptimisticVersion(tag, ValidateVersion(request.Version));

            if (!string.Equals(tag.Name, request.Name, StringComparison.Ordinal) &&
                await _tags.ExistsByNameAsync(request.Name, cancellationToken: cancellationToken))
            {
                throw new BusinessException($"标签「{request.Name}」已存在", ErrorCodes.BusinessRule);
            }

            var slug = await ResolveUpdateSlugAsync(tag, request.Slug, request.Name, cancellationToken);
            tag.Update(request.Name, slug);
            await _uow.SaveChangesAsync(cancellationToken);
            await InvalidateAsync(cancellationToken);

            return new TagDto(tag.Id, tag.Name, tag.Slug,
                await _tags.CountPostsAsync(tag.Id, cancellationToken), tag.Version);
        }

        public async Task DeleteAsync(Guid id, int version, CancellationToken cancellationToken = default)
        {
            var tag = await _tags.GetByIdAsync(id, cancellationToken)
                ?? throw new BusinessException("标签不存在", ErrorCodes.NotFound);

            _tags.ApplyOptimisticVersion(tag, ValidateVersion(version));

            _tags.Remove(tag);
            await _uow.SaveChangesAsync(cancellationToken);
            await InvalidateAsync(cancellationToken);
        }

        private Task InvalidateAsync(CancellationToken cancellationToken) =>
            Task.WhenAll(
                _cache.RemoveAsync(CacheKeys.Tags, cancellationToken),
                _cache.RemoveByPrefixAsync(CacheKeys.SeoPrefix, cancellationToken),
                _cache.RemoveAsync(CacheKeys.SiteStats, cancellationToken),
                _cache.RemoveByPrefixAsync(CacheKeys.PostsPrefix, cancellationToken));

        private async Task<string> ResolveCreateSlugAsync(string? requestedSlug, string name, Guid tagId,
            CancellationToken cancellationToken)
        {
            if (!string.IsNullOrWhiteSpace(requestedSlug))
            {
                return await SlugResolver.ResolveExplicitAsync(
                    requestedSlug,
                    "标签 slug",
                    candidate => _tags.ExistsBySlugAsync(candidate, excludeId: null, cancellationToken),
                    cancellationToken);
            }

            return await SlugResolver.GenerateAsync(
                _slugGenerator,
                SlugEntityKind.Tag,
                name,
                SlugRules.TagFallbackPrefix,
                tagId,
                candidate => _tags.ExistsBySlugAsync(candidate, excludeId: null, cancellationToken),
                cancellationToken);
        }

        private async Task<string> ResolveUpdateSlugAsync(TagEntity tag, string? requestedSlug, string name,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(requestedSlug))
            {
                if (!string.IsNullOrWhiteSpace(tag.Slug)) return tag.Slug;

                return await SlugResolver.GenerateAsync(
                    _slugGenerator,
                    SlugEntityKind.Tag,
                    name,
                    SlugRules.TagFallbackPrefix,
                    tag.Id,
                    candidate => _tags.ExistsBySlugAsync(candidate, excludeId: tag.Id, cancellationToken),
                    cancellationToken);
            }

            var normalized = SlugRules.ValidateExplicit(requestedSlug, "标签 slug");
            if (string.Equals(normalized, tag.Slug, StringComparison.Ordinal)) return tag.Slug;

            return await SlugResolver.ResolveExplicitAsync(
                normalized,
                "标签 slug",
                candidate => _tags.ExistsBySlugAsync(candidate, excludeId: tag.Id, cancellationToken),
                cancellationToken);
        }

        private static void ValidateName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new BusinessException("名称不能为空", ErrorCodes.InvalidArgument);
            if (name.Length > 50)
                throw new BusinessException("名称长度不能超过 50", ErrorCodes.InvalidArgument);
        }

        /// <summary>
        /// 校验乐观锁版本号。缺失/非法（&lt; 1）属于**参数错误**，必须在这里拦下：
        /// 仓储层对 &lt; 1 会抛 <see cref="ArgumentOutOfRangeException"/>，
        /// 那是「未处理异常」，最终表现为 500 —— 与其它资源的 4001 不一致。
        /// （文案与 CategoryService / PostService / UserService 保持一致。）
        /// </summary>
        private static int ValidateVersion(int version)
        {
            if (version < 1)
                throw new BusinessException("缺少合法的版本号，无法进行并发控制", ErrorCodes.InvalidArgument);
            return version;
        }
    }
}
