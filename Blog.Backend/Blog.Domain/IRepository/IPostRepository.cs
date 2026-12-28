using Blog.Domain.Entities;
using Blog.Domain.Entities.Base;

namespace Blog.Domain.IRepository
{
    public interface IPostRepository : IBaseRepository<Post>
    {

        /// <summary>slug 是否已被占用（排除软删；excludeId 用于更新时排除自己）</summary>
        Task<bool> ExistsBySlugAsync(string slug, Guid? excludeId = null, CancellationToken cancellationToken = default);
    }
}
