using Blog.Domain.Entities.Base;

namespace Blog.Domain.Entities
{
    public class Tag : BaseEntity
    {
        public string Name { get; private set; } = string.Empty;

        /// <summary>URL 友好标识（唯一，非空）：/tags/{slug}</summary>
        public string Slug { get; private set; } = string.Empty;

        // 导航属性
        public ICollection<Post> Posts { get; set; } = [];

        private Tag() { } // EF Core 需要一个无参构造函数

        public Tag(string name)
        {
            // 应用层要用 Id 生成确定性 fallback slug（tag-{Id前12位hex}）
            Id = Guid.NewGuid();
            CreatedAt = DateTimeOffset.UtcNow;
            IsDeleted = false;
            Name = name;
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
}
