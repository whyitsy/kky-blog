using System.Net;
using Blog.Tests.Infrastructure;

namespace Blog.Tests.Integration;

/// <summary>
/// 文章列表筛选集成测试（发布状态筛选 + 关键词组合过滤后的分页语义）。
///
/// <para>守的是三件事：</para>
/// <list type="number">
///   <item><b>状态筛选的权限边界</b>：<c>published</c> 只在 <c>includeUnpublished</c>
///         已决定的可见范围内收窄。匿名 <c>includeUnpublished=false&amp;published=false</c>
///         必须得到 0 条（而不是草稿）；<c>includeUnpublished=true</c> 未登录仍被拒绝；
///         Author 带 <c>includeUnpublished=true</c> 仍只能看到自己创建的。</item>
///   <item><b>状态筛选语义</b>：<c>published=true</c> 只已发布、<c>false</c> 只草稿、
///         不传不按状态筛。</item>
///   <item><b>关键词 + 过滤的组合分页</b>（回归）：修复前先对未过滤的 rankedIds 做
///         Skip/Take，再用过滤后的集合回查，导致被过滤掉的命中占着页码位置 ——
///         本页变少/空页、总数与页数对不上、跨页漏数据。这里用「标题命中 &gt; 摘要命中 &gt;
///         正文命中」的权重构造 3 条已发布 + 1 条草稿 + 1 条其他分类，逐页断言
///         total、页内条数、跨页无重复无遗漏，以及相关度排序仍然保留。</item>
/// </list>
///
/// <para><b>数据隔离</b>：集成测试共用一个库，因此每个用例都新建一个唯一分类，
/// 查询都带上该分类（关键词用例还用只含字母的唯一 token，避免 zhparser 把数字
/// 拆成独立 token 干扰匹配）。</para>
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class PostFilterTests
{
    private readonly ApiClient _api;

    public PostFilterTests(BlogApiFixture fixture) => _api = new ApiClient(fixture.CreateClient());

    // ---------------------------------------------------------------- 匿名：绝不能因 published=false 读到草稿

    [Fact]
    public async Task 匿名_发布状态筛选_只作用于已发布范围_绝不返回草稿()
    {
        var admin = await AdminTokenAsync();
        var categoryId = await CreateCategoryAsync(admin);
        var published = await CreatePostAsync(admin, "匿名状态-已发布", categoryId: categoryId, publish: true);
        var draft = await CreatePostAsync(admin, "匿名状态-草稿", categoryId: categoryId, publish: false);

        // includeUnpublished 缺省（false）+ published=false：范围先限定为已发布，再要求草稿 → 空集
        var draftScope = await ListAsync(
            $"categoryId={categoryId}&published=false&pageSize=100", token: null);
        Assert.Equal(0, draftScope.Total);
        Assert.Empty(draftScope.Items);
        Assert.DoesNotContain(draftScope.Items, x => x.Id == draft.Id);

        // published=true：只返回已发布
        var publishedScope = await ListAsync(
            $"categoryId={categoryId}&published=true&pageSize=100", token: null);
        Assert.Equal(1, publishedScope.Total);
        var only = Assert.Single(publishedScope.Items);
        Assert.Equal(published.Id, only.Id);
        Assert.NotNull(only.PublishedAt);
        Assert.DoesNotContain(publishedScope.Items, x => x.Id == draft.Id);

        // includeUnpublished 缺省 + 不传 published：仍只返回已发布
        var defaultScope = await ListAsync($"categoryId={categoryId}&pageSize=100", token: null);
        Assert.Equal(1, defaultScope.Total);
        Assert.Equal(published.Id, Assert.Single(defaultScope.Items).Id);

        // 匿名带 includeUnpublished=true 仍按现有业务被拒绝；无论响应如何都不能带出草稿
        var (status, _, data, _) = await _api.CallAsync<FilterPagedResult>(
            HttpMethod.Get, $"/api/posts?categoryId={categoryId}&includeUnpublished=true&published=false");
        Assert.True(status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"匿名请求含草稿列表应被拒绝，实际 {status}");
        Assert.DoesNotContain(data?.Items ?? [], x => x.Id == draft.Id);
    }

    // ---------------------------------------------------------------- 管理员：状态筛选语义

    [Fact]
    public async Task 管理员_含草稿列表_按发布状态筛选语义()
    {
        var admin = await AdminTokenAsync();
        var categoryId = await CreateCategoryAsync(admin);
        var p1 = await CreatePostAsync(admin, "管理员状态-已发布1", categoryId: categoryId, publish: true);
        var p2 = await CreatePostAsync(admin, "管理员状态-已发布2", categoryId: categoryId, publish: true);
        var draft = await CreatePostAsync(admin, "管理员状态-草稿", categoryId: categoryId, publish: false);

        // 不传 published：含草稿范围内不做状态过滤 → 全部 3 条
        var all = await ListAsync(
            $"categoryId={categoryId}&includeUnpublished=true&pageSize=100", admin);
        Assert.Equal(3, all.Total);
        Assert.Equal(
            new[] { p1.Id, p2.Id, draft.Id }.OrderBy(x => x),
            all.Items.Select(x => x.Id).OrderBy(x => x));

        // published=true：只有已发布
        var published = await ListAsync(
            $"categoryId={categoryId}&includeUnpublished=true&published=true&pageSize=100", admin);
        Assert.Equal(2, published.Total);
        Assert.DoesNotContain(published.Items, x => x.Id == draft.Id);
        Assert.All(published.Items, x => Assert.NotNull(x.PublishedAt));
        Assert.Equal(
            new[] { p1.Id, p2.Id }.OrderBy(x => x),
            published.Items.Select(x => x.Id).OrderBy(x => x));

        // published=false：只有草稿
        var drafts = await ListAsync(
            $"categoryId={categoryId}&includeUnpublished=true&published=false&pageSize=100", admin);
        Assert.Equal(1, drafts.Total);
        var onlyDraft = Assert.Single(drafts.Items);
        Assert.Equal(draft.Id, onlyDraft.Id);
        Assert.Null(onlyDraft.PublishedAt);

        // 即使管理员，includeUnpublished=false 时 published=false 也不能突破可见范围（0 条）
        var impossible = await ListAsync(
            $"categoryId={categoryId}&includeUnpublished=false&published=false&pageSize=100", admin);
        Assert.Equal(0, impossible.Total);
        Assert.Empty(impossible.Items);

        // includeUnpublished=false&published=true 仍是已发布 2 条
        var publicScope = await ListAsync(
            $"categoryId={categoryId}&includeUnpublished=false&published=true&pageSize=100", admin);
        Assert.Equal(2, publicScope.Total);
    }

    // ---------------------------------------------------------------- Author：状态筛选不得放宽「只看自己的」

    [Fact]
    public async Task 作者_含草稿列表带状态筛选_仍只能看到自己创建的()
    {
        var admin = await AdminTokenAsync();
        var author = await CreateAuthorAndLoginAsync(admin, "post-filter-author");
        var categoryId = await CreateCategoryAsync(admin);

        var adminPublished = await CreatePostAsync(admin, "作者隔离-管理员已发布", categoryId: categoryId, publish: true);
        var adminDraft = await CreatePostAsync(admin, "作者隔离-管理员草稿", categoryId: categoryId, publish: false);
        var ownPublished = await CreatePostAsync(author, "作者隔离-作者已发布", categoryId: categoryId, publish: true);
        var ownDraft = await CreatePostAsync(author, "作者隔离-作者草稿", categoryId: categoryId, publish: false);

        // 带 includeUnpublished=true 时服务层强制 OwnedByUserId = 当前作者（账号维度）
        var ownDrafts = await ListAsync(
            $"categoryId={categoryId}&includeUnpublished=true&published=false&pageSize=100", author);
        Assert.Equal(1, ownDrafts.Total);
        Assert.Equal(ownDraft.Id, Assert.Single(ownDrafts.Items).Id);
        Assert.DoesNotContain(ownDrafts.Items, x => x.Id == adminDraft.Id);

        var ownPublishedList = await ListAsync(
            $"categoryId={categoryId}&includeUnpublished=true&published=true&pageSize=100", author);
        Assert.Equal(1, ownPublishedList.Total);
        Assert.Equal(ownPublished.Id, Assert.Single(ownPublishedList.Items).Id);
        Assert.DoesNotContain(ownPublishedList.Items, x => x.Id == adminPublished.Id);

        var ownAll = await ListAsync(
            $"categoryId={categoryId}&includeUnpublished=true&pageSize=100", author);
        Assert.Equal(2, ownAll.Total);
        Assert.Equal(
            new[] { ownPublished.Id, ownDraft.Id }.OrderBy(x => x),
            ownAll.Items.Select(x => x.Id).OrderBy(x => x));
    }

    // ---------------------------------------------------------------- 回归：keyword + 过滤后的分页

    [Fact]
    public async Task 关键词加分类状态筛选_分页总数与跨页集合正确且保留相关度排序()
    {
        var admin = await AdminTokenAsync();
        var categoryA = await CreateCategoryAsync(admin);
        var categoryB = await CreateCategoryAsync(admin);
        var tagId = await CreateTagAsync(admin);
        var keyword = UniqueKeyword();

        // 权重：标题 A > 摘要 B > 正文 C，同分类内三篇已发布分别命中三个字段
        var titleHit = await CreatePostAsync(admin, $"{keyword} 标题命中",
            content: "正文不含目标词",
            summary: "仅用于回归测试的普通摘要",
            categoryId: categoryA, tagIds: [tagId], publish: true);
        var summaryHit = await CreatePostAsync(admin, "摘要命中",
            content: "正文不含目标词",
            summary: $"{keyword} 摘要命中内容",
            categoryId: categoryA, publish: true);
        var contentHit = await CreatePostAsync(admin, "正文命中",
            content: $"{keyword} 正文命中内容",
            summary: "仅用于回归测试的普通摘要",
            categoryId: categoryA, publish: true);

        // 其他分类的标题命中（相关度最高，但不该出现在 categoryA 的结果里，旧实现会让它占掉页码）
        var otherCategoryHit = await CreatePostAsync(admin, $"{keyword} 标题命中",
            content: "正文不含目标词",
            summary: "仅用于回归测试的普通摘要",
            categoryId: categoryB, tagIds: [tagId], publish: true);

        // 同分类草稿（includeUnpublished=true&published=true 时应被状态过滤掉）
        var draftHit = await CreatePostAsync(admin, $"{keyword} 草稿标题命中",
            content: "正文不含目标词",
            summary: "仅用于回归测试的普通摘要",
            categoryId: categoryA, publish: false);

        string BaseQuery(string extra) =>
            $"keyword={keyword}&categoryId={categoryA}&includeUnpublished=true&{extra}";

        // ---- published=true：过滤后恰好 3 条，相关度顺序 标题 > 摘要 > 正文
        var pagesOne = new List<FilterPagedResult>();
        for (var page = 1; page <= 3; page++)
        {
            var result = await ListAsync(BaseQuery($"published=true&page={page}&pageSize=1"), admin);
            Assert.Equal(3, result.Total);
            Assert.Equal(3, result.TotalPages);
            Assert.Equal(page, result.Page);
            Assert.Single(result.Items); // 旧实现：第 2 页会因 otherCategoryHit 占位而变空
            pagesOne.Add(result);
        }
        Assert.Equal(titleHit.Id, Assert.Single(pagesOne[0].Items).Id);
        Assert.Equal(summaryHit.Id, Assert.Single(pagesOne[1].Items).Id);
        Assert.Equal(contentHit.Id, Assert.Single(pagesOne[2].Items).Id);

        var allPageIds = pagesOne.SelectMany(p => p.Items.Select(i => i.Id)).ToList();
        Assert.Equal(3, allPageIds.Distinct().Count());
        Assert.Equal(
            new[] { titleHit.Id, summaryHit.Id, contentHit.Id }.OrderBy(x => x),
            allPageIds.OrderBy(x => x));
        Assert.DoesNotContain(otherCategoryHit.Id, allPageIds);
        Assert.DoesNotContain(draftHit.Id, allPageIds);

        // ---- pageSize=2：两页分别 [标题, 摘要] / [正文]，总数 3、页数 2
        var pageSizeTwoFirst = await ListAsync(BaseQuery("published=true&page=1&pageSize=2"), admin);
        Assert.Equal(3, pageSizeTwoFirst.Total);
        Assert.Equal(2, pageSizeTwoFirst.TotalPages);
        Assert.Equal(new[] { titleHit.Id, summaryHit.Id }, pageSizeTwoFirst.Items.Select(x => x.Id).ToArray());

        var pageSizeTwoSecond = await ListAsync(BaseQuery("published=true&page=2&pageSize=2"), admin);
        Assert.Equal(3, pageSizeTwoSecond.Total);
        Assert.Equal(contentHit.Id, Assert.Single(pageSizeTwoSecond.Items).Id);

        // ---- published=false：只有草稿
        var onlyDraft = await ListAsync(BaseQuery("published=false&page=1&pageSize=1"), admin);
        Assert.Equal(1, onlyDraft.Total);
        Assert.Equal(1, onlyDraft.TotalPages);
        Assert.Equal(draftHit.Id, Assert.Single(onlyDraft.Items).Id);

        // ---- 不传 published：过滤后 4 条（3 已发布 + 1 草稿），每页 1 条都必须有内容，
        //      标题命中的两篇（titleHit / draftHit）占前两页（同分按 Id 降序），随后是摘要、正文
        var fourPages = new List<FilterPagedResult>();
        for (var page = 1; page <= 4; page++)
        {
            var result = await ListAsync(BaseQuery($"page={page}&pageSize=1"), admin);
            Assert.Equal(4, result.Total);
            Assert.Equal(4, result.TotalPages);
            Assert.Single(result.Items); // 旧实现：第 2 页会因 otherCategoryHit 占位而变空
            fourPages.Add(result);
        }
        var fourPageIds = fourPages.SelectMany(p => p.Items.Select(i => i.Id)).ToList();
        Assert.Equal(4, fourPageIds.Distinct().Count());
        Assert.Equal(
            new[] { titleHit.Id, summaryHit.Id, contentHit.Id, draftHit.Id }.OrderBy(x => x),
            fourPageIds.OrderBy(x => x));
        Assert.Equal(
            new[] { titleHit.Id, draftHit.Id }.OrderBy(x => x),
            fourPages.Take(2).Select(p => Assert.Single(p.Items).Id).OrderBy(x => x));
        Assert.Equal(summaryHit.Id, Assert.Single(fourPages[2].Items).Id);
        Assert.Equal(contentHit.Id, Assert.Single(fourPages[3].Items).Id);

        // ---- 再叠加标签过滤：只有 titleHit 打了标签，仍应正确命中且顺序/总数不受其他分类占位影响
        var tagged = await ListAsync(
            BaseQuery($"published=true&tagId={tagId}&page=1&pageSize=10"), admin);
        Assert.Equal(1, tagged.Total);
        Assert.Equal(titleHit.Id, Assert.Single(tagged.Items).Id);
    }

    // ---------------------------------------------------------------- 辅助

    private Task<string> AdminTokenAsync() => _api.LoginAsync("admin@example.com", "Admin@12345");

    /// <summary>
    /// 生成只含字母的唯一检索词。
    /// zhparser 会把「字母+数字」拆成两个 token（实测 filtpagetokabc123 → filtpagetokabc &amp; 123），
    /// 纯字母才能保证整串是一个 token，且不会与其它用例的语料碰撞。
    /// </summary>
    private static string UniqueKeyword()
    {
        var hex = Guid.NewGuid().ToString("N")[..16];
        var letters = new string(hex.Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))).ToArray());
        return $"filterpagetoken{letters}";
    }

    private async Task<Guid> CreateCategoryAsync(string token)
    {
        var suffix = Guid.NewGuid().ToString("N");
        var (status, code, data, message) = await _api.CallAsync<FilterCategory>(
            HttpMethod.Post, "/api/categories", token,
            new { name = $"筛选测试分类-{suffix}", slug = $"filter-cat-{suffix}" });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"创建分类失败 status={status} code={code} message={message}");
        return data!.Id;
    }

    private async Task<Guid> CreateTagAsync(string token)
    {
        var suffix = Guid.NewGuid().ToString("N");
        var (status, code, data, message) = await _api.CallAsync<FilterTag>(
            HttpMethod.Post, "/api/tags", token,
            new { name = $"筛选测试标签-{suffix}", slug = $"filter-tag-{suffix}" });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"创建标签失败 status={status} code={code} message={message}");
        return data!.Id;
    }

    private async Task<FilterPostDetail> CreatePostAsync(
        string token,
        string title,
        Guid? categoryId = null,
        string content = "回归测试正文",
        string? summary = "回归测试摘要",
        Guid[]? tagIds = null,
        bool publish = true)
    {
        var (status, code, data, message) = await _api.CallAsync<FilterPostDetail>(
            HttpMethod.Post, "/api/posts", token, new
            {
                title,
                content,
                summary,
                coverImage = "",
                categoryId,
                tagIds = tagIds ?? [],
                collectionIds = Array.Empty<Guid>(),
                authorId = (Guid?)null,
                publish,
            });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"创建文章失败 status={status} code={code} message={message} title={title}");
        return data!;
    }

    private async Task<FilterPagedResult> ListAsync(string query, string? token)
    {
        var (status, code, data, message) = await _api.CallAsync<FilterPagedResult>(
            HttpMethod.Get, $"/api/posts?{query}", token);

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok && data is not null,
            $"列表查询失败 status={status} code={code} message={message} query={query}");
        return data!;
    }

    /// <summary>创建 Author 账号并登录（唯一邮箱，避免与种子数据冲突）</summary>
    private async Task<string> CreateAuthorAndLoginAsync(string adminToken, string prefix)
    {
        var email = $"{prefix}-{Guid.NewGuid():N}@example.com";
        const string password = "Author@12345";

        var (status, code, _, message) = await _api.CallAsync<object>(
            HttpMethod.Post, "/api/users", adminToken,
            new { email, password, role = "Author", authorId = (Guid?)null });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok,
            $"创建测试账号失败 status={status} code={code} message={message}");

        return await _api.LoginAsync(email, password);
    }
}

// ---- 响应模型（只声明测试用到的字段，避免与后端 DTO 强耦合）----

public sealed record FilterPagedResult(
    List<FilterPostCard> Items, int Total, int Page, int PageSize, int TotalPages);

public sealed record FilterPostCard(Guid Id, string Title, DateTimeOffset? PublishedAt);

public sealed record FilterPostDetail(Guid Id, string Title, int Version, DateTimeOffset? PublishedAt);

public sealed record FilterCategory(Guid Id);

public sealed record FilterTag(Guid Id);
