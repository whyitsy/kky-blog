using Blog.Domain.Entities.Base;

namespace Blog.Domain.Entities;

/// <summary>
/// 分类实体
/// </summary>
public class Category : BaseEntity
{
    public string Name { get; private set; } = string.Empty;

    /// <summary>URL 友好标识（唯一，非空）：/categories/{slug}</summary>
    public string Slug { get; private set; } = string.Empty;

    // 导航属性
    public ICollection<Post> Posts { get; set; } = [];

    private Category() { } // EF Core 需要一个无参构造函数

    public Category(string name)
    {
        // 应用层要用 Id 生成确定性 fallback slug（category-{Id前12位hex}）
        Id = Guid.NewGuid();
        Name = name;
        CreatedAt = DateTimeOffset.UtcNow;
        IsDeleted = false;
    }

    public void Update(string name, string slug)
    {
        Name = name;
        Slug = slug;
    }

    /// <summary>只更新 slug（创建时生成、后台回填时使用）</summary>
    public void UpdateSlug(string slug)
    {
        Slug = slug;
    }

}
