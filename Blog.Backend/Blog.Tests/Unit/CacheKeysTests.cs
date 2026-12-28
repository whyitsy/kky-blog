using System.Text.RegularExpressions;
using Blog.Application.Interfaces;
using Blog.Application.Services.Post;

namespace Blog.Tests.Unit;

/// <summary>
/// 缓存键规范的单测。守的是「版本段只有一个来源」这条不变量：
/// 任何把 <c>v1</c> 直接写进 key 的写法，都会在版本号提升时让那部分缓存
/// **静默地不失效**（旧 key 无人访问、靠 TTL 自然消失），而这一点在任何日志里都看不出来。
/// </summary>
public sealed class CacheKeysTests
{
    /// <summary>
    /// 归档键的版本段必须与其它文章键同源。
    ///
    /// <para>这是一条**不变量守卫**：修复前 <c>PostArchives</c> 把 <c>v1</c> 硬编码在字符串里，
    /// 与 <c>CacheKeys.Version</c> 各写一份；因为当前两边恰好都是 1，它改前改后都是绿的 ——
    /// 它的价值是在**将来**有人把 Version 提到 2（或重新写死 v2）时立刻变红。</para>
    /// </summary>
    [Fact]
    public void 归档键的版本段与其它文章键一致()
    {
        var version = ExtractVersion(CacheKeys.PostList(new PostQueryRequest()));

        Assert.Contains($":v{version}:", CacheKeys.PostArchives);
    }

    /// <summary>文章相关的键都必须落在同一个前缀下 —— 否则按前缀失效会漏（归档曾是一个隐患点）</summary>
    [Fact]
    public void 文章相关键都在同一个前缀下()
    {
        Assert.StartsWith(CacheKeys.PostsPrefix, CacheKeys.PostArchives);
        Assert.StartsWith(CacheKeys.PostsPrefix, CacheKeys.PostList(new PostQueryRequest()));
        Assert.StartsWith(CacheKeys.PostsPrefix, CacheKeys.PostDetail(Guid.NewGuid()));
    }

    /// <summary>维度缺省值统一用 <c>-</c> 占位，保持 key 段数固定，便于排查</summary>
    [Fact]
    public void 归档键的固定维度用占位符()
    {
        Assert.EndsWith(":-", CacheKeys.PostArchives);
    }

    /// <summary>按 slug 的公开只读详情键属于文章前缀（随文章变更一起失效），且与计数详情键不同</summary>
    [Fact]
    public void 按slug详情键在文章前缀下且独立于Id详情键()
    {
        var id = Guid.NewGuid();
        Assert.StartsWith(CacheKeys.PostsPrefix, CacheKeys.PostDetailBySlug("hello-world"));
        Assert.NotEqual(CacheKeys.PostDetail(id), CacheKeys.PostDetailBySlug("hello-world"));
    }

    /// <summary>
    /// 列表键必须带发布状态维度，三种取值（不筛 / 已发布 / 草稿）互不相等。
    ///
    /// <para>守的是「筛选结果串缓存」这条不变量：修复前 <c>PostList</c> 没有
    /// <c>Published</c> 维度，<c>published=true</c> 与 <c>published=false</c> 会落到同一个
    /// 缓存键上（谁先查谁的结果被另一方读到）。新增 <c>:pub…</c> 段后，
    /// 旧格式键（没有该段）也不会被新查询读到，旧缓存不混用。</para>
    /// </summary>
    [Fact]
    public void 列表键包含发布状态维度_三种取值互不相同()
    {
        var all = CacheKeys.PostList(new PostQueryRequest());
        var published = CacheKeys.PostList(new PostQueryRequest { Published = true });
        var draft = CacheKeys.PostList(new PostQueryRequest { Published = false });

        Assert.NotEqual(all, published);
        Assert.NotEqual(all, draft);
        Assert.NotEqual(published, draft);

        // 缺省值用 - 占位，与其它维度一致；同时旧格式键（结尾是 :u…）不会再命中
        Assert.EndsWith(":pub-", all);
        Assert.EndsWith(":pub1", published);
        Assert.EndsWith(":pub0", draft);
    }

    /// <summary>发布状态只是新增维度：其它维度相同的查询仍共享同一前缀，便于按前缀失效</summary>
    [Fact]
    public void 发布状态维度不影响按前缀失效()
    {
        var published = CacheKeys.PostList(new PostQueryRequest { Published = true });
        var draft = CacheKeys.PostList(new PostQueryRequest { Published = false });

        Assert.StartsWith(CacheKeys.PostsPrefix, published);
        Assert.StartsWith(CacheKeys.PostsPrefix, draft);
        Assert.Equal(published[..(published.LastIndexOf(":pub", StringComparison.Ordinal))],
            draft[..(draft.LastIndexOf(":pub", StringComparison.Ordinal))]);
    }

    /// <summary>sitemap/RSS/robots 键在 SEO 前缀下、版本段同源，且缓存键包含规范域名</summary>
    [Fact]
    public void Seo键在统一前缀下_版本同源_并区分规范域名()
    {
        var version = ExtractVersion(CacheKeys.PostList(new PostQueryRequest()));
        var sitemapA = CacheKeys.Sitemap("https://a.example");
        var sitemapB = CacheKeys.Sitemap("https://b.example");

        Assert.StartsWith(CacheKeys.SeoPrefix, sitemapA);
        Assert.Contains($":v{version}:", sitemapA);
        Assert.NotEqual(sitemapA, sitemapB);
        Assert.StartsWith(CacheKeys.SeoPrefix, CacheKeys.Rss("https://a.example"));
        Assert.StartsWith(CacheKeys.SeoPrefix, CacheKeys.Robots("https://a.example"));
    }

    private static string ExtractVersion(string key)
    {
        var match = Regex.Match(key, ":v(\\d+):");
        Assert.True(match.Success, $"缓存键里应当有版本段：{key}");
        return match.Groups[1].Value;
    }
}
