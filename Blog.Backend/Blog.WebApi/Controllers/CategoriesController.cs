using Blog.Application.Common;
using Blog.Application.Common.Exceptions;
using Blog.Application.Services.Category;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Blog.WebApi.Controllers
{
    /// <summary>分类：按钮墙 + 管理</summary>
    [ApiController]
    [Route("api/categories")]
    public class CategoriesController : ControllerBase
    {
        private readonly ICategoryService _categories;

        public CategoriesController(ICategoryService categories)
        {
            _categories = categories;
        }

        /// <summary>全部分类（含已发布文章数，用于分类页按钮墙）</summary>
        [HttpGet]
        public async Task<ApiResponse<List<CategoryDto>>> GetAll(CancellationToken cancellationToken)
        {
            var items = await _categories.GetAllAsync(cancellationToken);
            return ApiResponse<List<CategoryDto>>.Ok(items);
        }

        /// <summary>按 slug 取分类（公开只读；不存在/非法 slug 返回 404）</summary>
        [HttpGet("by-slug/{slug}")]
        public async Task<ApiResponse<CategoryDto>> GetBySlug(string slug, CancellationToken cancellationToken)
        {
            var item = await _categories.GetBySlugAsync(slug, cancellationToken)
                ?? throw new BusinessException("分类不存在", ErrorCodes.NotFound);
            return ApiResponse<CategoryDto>.Ok(item);
        }

        /// <summary>创建分类（仅管理员；Author 不能创建分类/标签）</summary>
        [HttpPost]
        [Authorize(Policy = "AdminOnly")]
        public async Task<ApiResponse<CategoryDto>> Create([FromBody] CreateCategoryRequest request, CancellationToken cancellationToken)
        {
            var created = await _categories.CreateAsync(request, cancellationToken);
            return ApiResponse<CategoryDto>.Ok(created);
        }

        /// <summary>更新分类（仅管理员，乐观锁）</summary>
        [HttpPut("{id:guid}")]
        [Authorize(Policy = "AdminOnly")]
        public async Task<ApiResponse<CategoryDto>> Update(Guid id, [FromBody] UpdateCategoryRequest request, CancellationToken cancellationToken)
        {
            var updated = await _categories.UpdateAsync(id, request, cancellationToken);
            return ApiResponse<CategoryDto>.Ok(updated);
        }

        /// <summary>软删除分类（仅管理员，乐观锁）</summary>
        [HttpDelete("{id:guid}")]
        [Authorize(Policy = "AdminOnly")]
        public async Task<ApiResponse<object?>> Delete(Guid id, [FromQuery] int version, CancellationToken cancellationToken)
        {
            await _categories.DeleteAsync(id, version, cancellationToken);
            return ApiResponse.Ok();
        }
    }
}
