namespace Blog.Application.Services.Seo
{
    /// <summary>
    /// 管理端受控的 slug 回填：只替换仍是 fallback 形态（post-xxxxxxxxxxxx 等）的存量
    /// Post/Category/Tag slug，用 DeepSeek 生成可读短英文 slug；人工设置过的 slug 不会被改动。
    /// </summary>
    public interface ISeoBackfillService
    {
        /// <summary>每类（Post/Category/Tag）本次最多处理多少条；返回统计与剩余量</summary>
        Task<SlugBackfillResultDto> BackfillSlugsAsync(int limit = 50,
            CancellationToken cancellationToken = default);
    }
}
