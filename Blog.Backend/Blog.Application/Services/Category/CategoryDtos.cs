namespace Blog.Application.Services.Category
{
    /// <summary>分类列表项（含 slug 与文章数，用于分类墙/按 slug 页；Version 为乐观锁版本号）</summary>
    public record CategoryDto(Guid Id, string Name, string Slug, int PostCount, int Version);

    /// <summary>Slug 可选：留空自动生成（DeepSeek → 失败回退 category-{Id前12位hex}）</summary>
    public record CreateCategoryRequest(string Name, string? Slug = null);

    /// <summary>
    /// 更新分类：Version 为乐观锁版本号，并发冲突时返回 409。
    /// Slug 为 null/空白时保留原 slug（不自动改写已有地址）；显式传入时校验格式与唯一性。
    /// </summary>
    public record UpdateCategoryRequest(string Name, int Version, string? Slug = null);
}
