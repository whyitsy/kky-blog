using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Interfaces;
using Blog.Application.Services.Seo;
using Blog.Domain.Entities;
using Blog.Domain.IRepository;
using CategoryEntity = Blog.Domain.Entities.Category;

namespace Blog.Application.Services.Category
{
    public class CategoryService : ICategoryService
    {
        private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(30);

        private readonly ICategoryRepository _categories;
        private readonly ICategoryQueryRepository _categoryQuery;
        private readonly IUnitOfWork _uow;
        private readonly ICacheService _cache;
        private readonly ISlugGenerator _slugGenerator;

        public CategoryService(
            ICategoryRepository categories,
            ICategoryQueryRepository categoryQuery,
            IUnitOfWork uow,
            ICacheService cache,
            ISlugGenerator slugGenerator)
        {
            _categories = categories;
            _categoryQuery = categoryQuery;
            _uow = uow;
            _cache = cache;
            _slugGenerator = slugGenerator;
        }

        public async Task<List<CategoryDto>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            var items = await _cache.GetOrCreateAsync(
                CacheKeys.Categories,
                ct => _categoryQuery.GetAllWithPostCountAsync(ct),
                CacheTtl,
                cacheNull: true,
                cancellationToken);

            return items ?? [];
        }

        public Task<CategoryDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
        {
            var normalized = SlugRules.Normalize(slug);
            if (!SlugRules.IsValid(normalized)) return Task.FromResult<CategoryDto?>(null);
            return _categoryQuery.GetBySlugAsync(normalized, cancellationToken);
        }

        public async Task<CategoryDto> CreateAsync(CreateCategoryRequest request, CancellationToken cancellationToken = default)
        {
            ValidateName(request.Name);

            if (await _categories.ExistsByNameAsync(request.Name, cancellationToken: cancellationToken))
                throw new BusinessException($"分类「{request.Name}」已存在", ErrorCodes.BusinessRule);

            var category = new CategoryEntity(request.Name);
            // slug：显式传入 → 校验/冲突 4003；留空 → DeepSeek 生成，失败回退 category-{Id前12位hex}
            var slug = await ResolveCreateSlugAsync(request.Slug, request.Name, category.Id, cancellationToken);
            category.UpdateSlug(slug);

            await _categories.AddAsync(category, cancellationToken);
            await _uow.SaveChangesAsync(cancellationToken);
            await InvalidateAsync(cancellationToken);

            return new CategoryDto(category.Id, category.Name, category.Slug, 0, category.Version);
        }

        public async Task<CategoryDto> UpdateAsync(Guid id, UpdateCategoryRequest request, CancellationToken cancellationToken = default)
        {
            ValidateName(request.Name);

            var category = await _categories.GetByIdAsync(id, cancellationToken)
                ?? throw new BusinessException("分类不存在", ErrorCodes.NotFound);

            // 乐观锁：UPDATE ... WHERE "Version" = @expected
            _categories.ApplyOptimisticVersion(category, ValidateVersion(request.Version));

            if (!string.Equals(category.Name, request.Name, StringComparison.Ordinal) &&
                await _categories.ExistsByNameAsync(request.Name, cancellationToken: cancellationToken))
            {
                throw new BusinessException($"分类「{request.Name}」已存在", ErrorCodes.BusinessRule);
            }

            var slug = await ResolveUpdateSlugAsync(category, request.Slug, request.Name, cancellationToken);
            category.Update(request.Name, slug);
            await _uow.SaveChangesAsync(cancellationToken);
            await InvalidateAsync(cancellationToken);

            return new CategoryDto(category.Id, category.Name, category.Slug,
                await CountPosts(category.Id, cancellationToken), category.Version);
        }

        public async Task DeleteAsync(Guid id, int version, CancellationToken cancellationToken = default)
        {
            var category = await _categories.GetByIdAsync(id, cancellationToken)
                ?? throw new BusinessException("分类不存在", ErrorCodes.NotFound);

            _categories.ApplyOptimisticVersion(category, ValidateVersion(version));

            // 软删除（发的是 UPDATE IsDeleted，不是 DELETE）：数据库层的 ON DELETE SET NULL
            // **不会**触发，文章行的 CategoryId 仍指向这条已软删的分类 —— 按分类过滤照常可用，
            // 只是查询投影里的分类名会变 null（全局查询过滤器 !IsDeleted 把分类挡掉了）。
            _categories.Remove(category);
            await _uow.SaveChangesAsync(cancellationToken);
            await InvalidateAsync(cancellationToken);
        }

        private static int ValidateVersion(int version)
        {
            if (version < 1)
                throw new BusinessException("缺少合法的版本号，无法进行并发控制", ErrorCodes.InvalidArgument);
            return version;
        }

        private Task<int> CountPosts(Guid categoryId, CancellationToken cancellationToken) =>
            _categories.CountPostsAsync(categoryId, cancellationToken);

        private Task InvalidateAsync(CancellationToken cancellationToken) =>
            Task.WhenAll(
                _cache.RemoveAsync(CacheKeys.Categories, cancellationToken),
                _cache.RemoveByPrefixAsync(CacheKeys.SeoPrefix, cancellationToken),
                _cache.RemoveAsync(CacheKeys.SiteStats, cancellationToken),
                _cache.RemoveByPrefixAsync(CacheKeys.PostsPrefix, cancellationToken));

        private async Task<string> ResolveCreateSlugAsync(string? requestedSlug, string name, Guid categoryId,
            CancellationToken cancellationToken)
        {
            if (!string.IsNullOrWhiteSpace(requestedSlug))
            {
                return await SlugResolver.ResolveExplicitAsync(
                    requestedSlug,
                    "分类 slug",
                    candidate => _categories.ExistsBySlugAsync(candidate, excludeId: null, cancellationToken),
                    cancellationToken);
            }

            return await SlugResolver.GenerateAsync(
                _slugGenerator,
                SlugEntityKind.Category,
                name,
                SlugRules.CategoryFallbackPrefix,
                categoryId,
                candidate => _categories.ExistsBySlugAsync(candidate, excludeId: null, cancellationToken),
                cancellationToken);
        }

        private async Task<string> ResolveUpdateSlugAsync(CategoryEntity category, string? requestedSlug, string name,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(requestedSlug))
            {
                if (!string.IsNullOrWhiteSpace(category.Slug)) return category.Slug;

                return await SlugResolver.GenerateAsync(
                    _slugGenerator,
                    SlugEntityKind.Category,
                    name,
                    SlugRules.CategoryFallbackPrefix,
                    category.Id,
                    candidate => _categories.ExistsBySlugAsync(candidate, excludeId: category.Id, cancellationToken),
                    cancellationToken);
            }

            var normalized = SlugRules.ValidateExplicit(requestedSlug, "分类 slug");
            if (string.Equals(normalized, category.Slug, StringComparison.Ordinal)) return category.Slug;

            return await SlugResolver.ResolveExplicitAsync(
                normalized,
                "分类 slug",
                candidate => _categories.ExistsBySlugAsync(candidate, excludeId: category.Id, cancellationToken),
                cancellationToken);
        }

        private static void ValidateName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new BusinessException("名称不能为空", ErrorCodes.InvalidArgument);
            if (name.Length > 100)
                throw new BusinessException("名称长度不能超过 100", ErrorCodes.InvalidArgument);
        }
    }
}
