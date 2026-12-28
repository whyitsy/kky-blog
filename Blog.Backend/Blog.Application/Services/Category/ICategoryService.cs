using Blog.Application.Common;
using Blog.Application.Services.Category;

namespace Blog.Application.Services.Category
{
    public interface ICategoryService
    {
        Task<List<CategoryDto>> GetAllAsync(CancellationToken cancellationToken = default);

        /// <summary>按 slug 取分类（公开只读）；非法 slug 视为不存在</summary>
        Task<CategoryDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

        Task<CategoryDto> CreateAsync(CreateCategoryRequest request, CancellationToken cancellationToken = default);
        Task<CategoryDto> UpdateAsync(Guid id, UpdateCategoryRequest request, CancellationToken cancellationToken = default);
        Task DeleteAsync(Guid id, int version, CancellationToken cancellationToken = default);
    }
}
