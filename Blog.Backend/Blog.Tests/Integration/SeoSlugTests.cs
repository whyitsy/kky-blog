using System.Net;
using Blog.Application.Common;
using Blog.Infrastructure.Persistence;
using Blog.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Tests.Integration;

/// <summary>
/// slug 与 SEO 字段的端点级测试：
///   - 新文章无 slug 时：DeepSeek 未配置 → 确定性 fallback（post-{Id前12位hex}）；
///   - 显式 slug 的规范化、格式校验（4001）与唯一冲突（4003）；
///   - 更新时不传 slug 保留原值；改 slug 后旧 slug 不再解析（不做旧 URL 301/SlugHistory）；
///   - 文章 SEO 字段创建/更新/清空、OG 图白名单与长度上限；
///   - 分类/标签 slug 自动生成、唯一、按 slug 读取；
///   - 按 slug 读取文章是**只读**（ViewCount 不变），草稿与软删 404；
///   - 后台回填接口的权限与「未配置 Key 明确报错」。
///
/// DeepSeek 成功路径（fake HTTP handler）与回填行为见 SeoBackfillTests.cs。
/// </summary>
[Collection(BlogApiCollection.Name)]
public sealed class SeoSlugTests
{
    private readonly BlogApiFixture _fixture;
    private readonly ApiClient _api;
    private string? _adminToken;

    public SeoSlugTests(BlogApiFixture fixture)
    {
        _fixture = fixture;
        _api = new ApiClient(fixture.CreateClient());
    }

    private async Task<string> AdminAsync() =>
        _adminToken ??= await _api.LoginAsync("admin@example.com", "Admin@12345");

    // ------------------------------------------------------------------ 文章 slug

    [Fact]
    public async Task 创建文章_无slug_未配置DeepSeek时使用确定性fallback()
    {
        var admin = await AdminAsync();

        var post = await SeoTestSupport.CreatePostAsync(_api, admin, publish: true);

        Assert.NotEqual(Guid.Empty, post.Id);
        var expected = $"post-{post.Id:N}"[..17];
        Assert.Equal(expected, post.Slug);
        Assert.Matches("^post-[0-9a-f]{12}$", post.Slug);
    }

    [Fact]
    public async Task 创建文章_显式slug_规范化后保存()
    {
        var admin = await AdminAsync();
        var slug = $"my-custom-slug-{Guid.NewGuid():N}";

        var post = await SeoTestSupport.CreatePostAsync(_api, admin, slug: $"  MY-CUSTOM-SLUG-{slug[("my-custom-slug-".Length)..]}  ");

        Assert.Equal(slug, post.Slug);
    }

    [Theory]
    [InlineData("Bad Slug!")]
    [InlineData("a--b")]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    [InlineData("under_score")]
    public async Task 创建文章_非法slug_应4001并带字段名(string slug)
    {
        var admin = await AdminAsync();

        var (status, code, _, message) = await _api.CallAsync<SeoPostDetail>(
            HttpMethod.Post, "/api/posts", admin,
            new
            {
                title = $"非法slug-{Guid.NewGuid():N}",
                content = "正文",
                summary = (string?)null,
                coverImage = "",
                categoryId = (Guid?)null,
                tagIds = Array.Empty<Guid>(),
                collectionIds = Array.Empty<Guid>(),
                authorId = (Guid?)null,
                publish = false,
                slug,
            });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(Codes.InvalidArgument, code);
        Assert.Contains("文章 slug", message);
    }

    [Fact]
    public async Task 创建文章_slug超200字_应4001()
    {
        var admin = await AdminAsync();

        var (status, code, _, message) = await _api.CallAsync<SeoPostDetail>(
            HttpMethod.Post, "/api/posts", admin,
            new
            {
                title = $"超长slug-{Guid.NewGuid():N}",
                content = "正文",
                summary = (string?)null,
                coverImage = "",
                categoryId = (Guid?)null,
                tagIds = Array.Empty<Guid>(),
                collectionIds = Array.Empty<Guid>(),
                authorId = (Guid?)null,
                publish = false,
                slug = new string('a', 201),
            });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(Codes.InvalidArgument, code);
        Assert.Contains("文章 slug", message);
        Assert.Contains("200", message);
    }

    [Fact]
    public async Task 创建文章_显式slug重复_应4003()
    {
        var admin = await AdminAsync();
        var slug = $"dup-slug-{Guid.NewGuid():N}";

        await SeoTestSupport.CreatePostAsync(_api, admin, slug: slug, publish: false);

        var (status, code, _, message) = await _api.CallAsync<SeoPostDetail>(
            HttpMethod.Post, "/api/posts", admin,
            new
            {
                title = $"重复slug-{Guid.NewGuid():N}",
                content = "正文",
                summary = (string?)null,
                coverImage = "",
                categoryId = (Guid?)null,
                tagIds = Array.Empty<Guid>(),
                collectionIds = Array.Empty<Guid>(),
                authorId = (Guid?)null,
                publish = false,
                slug,
            });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(Codes.DuplicateResource, code);
        Assert.Contains("已被占用", message);
    }

    [Fact]
    public async Task 更新文章_不传slug保留原值_显式冲突4003_改slug后旧slug失效()
    {
        var admin = await AdminAsync();
        var oldSlug = $"old-slug-{Guid.NewGuid():N}";
        var otherSlug = $"other-slug-{Guid.NewGuid():N}";
        var newSlug = $"new-slug-{Guid.NewGuid():N}";

        var post = await SeoTestSupport.CreatePostAsync(_api, admin, slug: oldSlug);
        await SeoTestSupport.CreatePostAsync(_api, admin, slug: otherSlug);

        // 1) 显式传入不冲突的新 slug → 成功
        var updated = await UpdatePostAsync(admin, post, slug: newSlug);
        Assert.True(updated.Status == HttpStatusCode.OK && updated.Code == Codes.Ok,
            $"改 slug 应成功，实际 {updated.Status}/{updated.Code} {updated.Message}");
        Assert.Equal(newSlug, updated.Data!.Slug);

        // 2) 不传 slug（null）→ 保留原值，不自动回退/改写
        var kept = await UpdatePostAsync(admin, updated.Data, slug: null);
        Assert.True(kept.Status == HttpStatusCode.OK && kept.Code == Codes.Ok,
            $"不传 slug 的更新应成功，实际 {kept.Status}/{kept.Code} {kept.Message}");
        Assert.Equal(newSlug, kept.Data!.Slug);

        // 3) 显式改成别人的 slug → 4003
        var conflict = await UpdatePostAsync(admin, kept.Data, slug: otherSlug);
        Assert.Equal(HttpStatusCode.BadRequest, conflict.Status);
        Assert.Equal(Codes.DuplicateResource, conflict.Code);
        Assert.Contains("已被占用", conflict.Message);

        // 4) 旧 slug 不再解析（不做旧 URL 重定向/SlugHistory），新 slug 可读
        var oldLookup = await _api.CallAsync<SeoPostDetail>(HttpMethod.Get, $"/api/posts/by-slug/{oldSlug}");
        Assert.Equal(HttpStatusCode.NotFound, oldLookup.Status);
        Assert.Equal(Codes.NotFound, oldLookup.Code);

        var newLookup = await _api.CallAsync<SeoPostDetail>(HttpMethod.Get, $"/api/posts/by-slug/{newSlug}");
        Assert.Equal(HttpStatusCode.OK, newLookup.Status);
        Assert.Equal(newSlug, newLookup.Data!.Slug);
    }

    [Fact]
    public async Task 文章SEO字段_创建更新_可选保留与清空_OG图白名单与长度校验()
    {
        var admin = await AdminAsync();
        var slug = $"seo-fields-{Guid.NewGuid():N}";
        const string seoTitle = "SEO 标题：测试";
        const string meta = "这是 Meta 描述，用于测试 SEO 字段的保存与清空。";

        var created = await SeoTestSupport.CreatePostAsync(
            _api, admin, slug: slug, seoTitle: seoTitle, metaDescription: meta,
            ogImage: SeoTestSupport.GoodOgImageUrl);

        Assert.Equal(seoTitle, created.SeoTitle);
        Assert.Equal(meta, created.MetaDescription);
        Assert.Equal(SeoTestSupport.GoodOgImageUrl, created.OgImage);

        // 旧管理端风格的更新（完全没有 SEO 字段）：SEO 字段应保留而不是被清空
        var (legacyStatus, legacyCode, legacyData, legacyMessage) = await _api.CallAsync<SeoPostDetail>(
            HttpMethod.Put, $"/api/posts/{created.Id}", admin,
            new
            {
                title = created.Title,
                content = "更新后的正文",
                summary = (string?)null,
                coverImage = "",
                categoryId = (Guid?)null,
                tagIds = Array.Empty<Guid>(),
                collectionIds = Array.Empty<Guid>(),
                version = created.Version,
            });
        Assert.True(legacyStatus == HttpStatusCode.OK && legacyCode == Codes.Ok,
            $"旧客户端更新失败 {legacyStatus}/{legacyCode} {legacyMessage}");
        Assert.Equal(seoTitle, legacyData!.SeoTitle);
        Assert.Equal(meta, legacyData.MetaDescription);
        Assert.Equal(SeoTestSupport.GoodOgImageUrl, legacyData.OgImage);
        Assert.Equal(slug, legacyData.Slug);

        // 显式传空字符串 = 清空
        var cleared = await UpdatePostAsync(
            admin, legacyData, slug: null, seoTitle: "", metaDescription: "", ogImage: "");
        Assert.True(cleared.Status == HttpStatusCode.OK && cleared.Code == Codes.Ok,
            $"清空 SEO 字段失败 {cleared.Status}/{cleared.Code} {cleared.Message}");
        Assert.Null(cleared.Data!.SeoTitle);
        Assert.Null(cleared.Data.MetaDescription);
        Assert.Null(cleared.Data.OgImage);

        // 非法 OG 图（外链）→ 4001，带字段名
        var badOg = await UpdatePostAsync(admin, cleared.Data, slug: null, ogImage: SeoTestSupport.EvilMediaUrl);
        Assert.Equal(HttpStatusCode.BadRequest, badOg.Status);
        Assert.Equal(Codes.InvalidArgument, badOg.Code);
        Assert.Contains("OG", badOg.Message);

        // SEO 标题超 200 / Meta 描述超 300 → 4001
        var longSeoTitle = await UpdatePostAsync(
            admin, cleared.Data, slug: null, seoTitle: new string('标', FieldLimits.PostSeoTitle + 1));
        Assert.Equal(HttpStatusCode.BadRequest, longSeoTitle.Status);
        Assert.Equal(Codes.InvalidArgument, longSeoTitle.Code);
        Assert.Contains("SEO 标题", longSeoTitle.Message);

        var longMeta = await UpdatePostAsync(
            admin, cleared.Data, slug: null, metaDescription: new string('描', FieldLimits.PostMetaDescription + 1));
        Assert.Equal(HttpStatusCode.BadRequest, longMeta.Status);
        Assert.Equal(Codes.InvalidArgument, longMeta.Code);
        Assert.Contains("Meta 描述", longMeta.Message);
    }

    // ------------------------------------------------------------------ 按 slug 读取（只读）

    [Fact]
    public async Task 按slug读取文章_只读不计数_草稿与软删返回404()
    {
        var admin = await AdminAsync();
        var publishedSlug = $"readonly-published-{Guid.NewGuid():N}";
        var draftSlug = $"readonly-draft-{Guid.NewGuid():N}";

        var published = await SeoTestSupport.CreatePostAsync(
            _api, admin, publish: true, slug: publishedSlug,
            seoTitle: "只读测试标题", metaDescription: "只读测试描述");
        var draft = await SeoTestSupport.CreatePostAsync(_api, admin, publish: false, slug: draftSlug);

        Assert.Equal(0, await ViewCountInDatabaseAsync(published.Id));

        // 匿名按 slug 读 3 次：200、内容含 slug/SEO 字段
        for (var i = 0; i < 3; i++)
        {
            var (status, code, data, message) = await _api.CallAsync<SeoPostDetail>(
                HttpMethod.Get, $"/api/posts/by-slug/{publishedSlug}");
            Assert.True(status == HttpStatusCode.OK && code == Codes.Ok,
                $"按 slug 读取应 200，实际 {status}/{code} {message}");
            Assert.Equal(publishedSlug, data!.Slug);
            Assert.Equal("只读测试标题", data.SeoTitle);
            Assert.Equal("只读测试描述", data.MetaDescription);
        }

        // ViewCount 必须没有变化（by-slug 不计数、不写分析事件）
        Assert.Equal(0, await ViewCountInDatabaseAsync(published.Id));

        // 对照：旧 Id GET 也不再计数（A06 已切换：计数只来自事件物化，不再由 GET 自增）
        var byId = await _api.CallAsync<SeoPostDetail>(HttpMethod.Get, $"/api/posts/{published.Id}");
        Assert.Equal(HttpStatusCode.OK, byId.Status);
        Assert.Equal(0, await ViewCountInDatabaseAsync(published.Id));

        // 再按 slug 读两次，仍然不计数
        for (var i = 0; i < 2; i++)
        {
            var bySlug = await _api.CallAsync<SeoPostDetail>(HttpMethod.Get, $"/api/posts/by-slug/{publishedSlug}");
            Assert.Equal(HttpStatusCode.OK, bySlug.Status);
        }
        Assert.Equal(0, await ViewCountInDatabaseAsync(published.Id));

        // 草稿：匿名与管理员都通过公开 slug 接口读不到（404，不暴露存在性）
        var anonDraft = await _api.CallAsync<SeoPostDetail>(HttpMethod.Get, $"/api/posts/by-slug/{draftSlug}");
        Assert.Equal(HttpStatusCode.NotFound, anonDraft.Status);
        Assert.Equal(Codes.NotFound, anonDraft.Code);

        var adminDraft = await _api.CallAsync<SeoPostDetail>(
            HttpMethod.Get, $"/api/posts/by-slug/{draftSlug}", admin);
        Assert.Equal(HttpStatusCode.NotFound, adminDraft.Status);

        // 软删后：公开 slug 接口 404
        var delete = await _api.CallAsync<object>(
            HttpMethod.Delete, $"/api/posts/{published.Id}?version={published.Version}", admin);
        Assert.Equal(HttpStatusCode.OK, delete.Status);

        var deletedLookup = await _api.CallAsync<SeoPostDetail>(
            HttpMethod.Get, $"/api/posts/by-slug/{publishedSlug}");
        Assert.Equal(HttpStatusCode.NotFound, deletedLookup.Status);
    }

    [Fact]
    public async Task 按slug读取文章_不存在或非法slug_返回404()
    {
        var missing = await _api.CallAsync<SeoPostDetail>(
            HttpMethod.Get, $"/api/posts/by-slug/does-not-exist-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
        Assert.Equal(Codes.NotFound, missing.Code);

        // 非法格式（空格）—— 路由可以匹配到，但服务层视为不存在
        var invalid = await _api.CallAsync<SeoPostDetail>(
            HttpMethod.Get, "/api/posts/by-slug/Not_A_Slug");
        Assert.Equal(HttpStatusCode.NotFound, invalid.Status);
    }

    [Fact]
    public async Task 文章DTO_详情与列表卡片都带分类slug与标签slug()
    {
        var admin = await AdminAsync();
        var category = await SeoTestSupport.CreateCategoryAsync(
            _api, admin, slug: $"dto-cat-{Guid.NewGuid():N}");
        var tag = await SeoTestSupport.CreateTagAsync(
            _api, admin, slug: $"dto-tag-{Guid.NewGuid():N}");
        var title = $"DTO契约文章-{Guid.NewGuid():N}";
        var post = await SeoTestSupport.CreatePostAsync(
            _api, admin, publish: true, title: title,
            slug: $"dto-post-{Guid.NewGuid():N}",
            categoryId: category.Id, tagIds: [tag.Id]);

        // 创建响应（详情投影）
        Assert.Equal(category.Slug, post.CategorySlug);
        var createdTag = Assert.Single(post.Tags);
        Assert.Equal(tag.Id, createdTag.Id);
        Assert.Equal(tag.Slug, createdTag.Slug);

        // 按 slug 读取详情同样带分类/标签 slug
        var bySlug = await _api.CallAsync<SeoPostDetail>(
            HttpMethod.Get, $"/api/posts/by-slug/{post.Slug}");
        Assert.Equal(HttpStatusCode.OK, bySlug.Status);
        Assert.Equal(category.Slug, bySlug.Data!.CategorySlug);
        Assert.Equal(tag.Slug, Assert.Single(bySlug.Data.Tags).Slug);

        // 列表卡片（PostCardDto 投影）最近发布 → 第一页可见
        var list = await _api.CallAsync<SeoPaged<SeoPostCard>>(HttpMethod.Get, "/api/posts?pageSize=50");
        Assert.Equal(HttpStatusCode.OK, list.Status);
        var card = list.Data!.Items.SingleOrDefault(x => x.Id == post.Id);
        Assert.NotNull(card);
        Assert.Equal(post.Slug, card!.Slug);
        Assert.Equal(category.Id, card.CategoryId);
        Assert.Equal(category.Slug, card.CategorySlug);
        Assert.Equal(tag.Slug, Assert.Single(card.Tags).Slug);
        _ = title;
    }

    [Fact]
    public async Task 归档与专栏条目都带文章slug()
    {
        var admin = await AdminAsync();
        var collectionSlug = $"seo-col-{Guid.NewGuid():N}";

        var (colStatus, colCode, collection, colMessage) = await _api.CallAsync<SeoCollectionBrief>(
            HttpMethod.Post, "/api/collections", admin,
            new
            {
                title = $"SEO 测试专栏-{Guid.NewGuid():N}",
                slug = collectionSlug,
                description = (string?)null,
                coverImage = "",
                sortOrder = 0,
                isPublished = true,
            });
        Assert.True(colStatus == HttpStatusCode.OK && colCode == Codes.Ok && collection is not null,
            $"创建专栏失败 {colStatus}/{colCode} {colMessage}");

        var postSlug = $"archive-slug-{Guid.NewGuid():N}";
        var post = await SeoTestSupport.CreatePostAsync(
            _api, admin, publish: true, slug: postSlug,
            collectionIds: [collection!.Id]);

        // 归档条目带 slug（供 /post/{slug}）
        var (archiveStatus, archiveCode, archive, archiveMessage) = await _api.CallAsync<List<SeoArchiveGroup>>(
            HttpMethod.Get, "/api/posts/archives");
        Assert.True(archiveStatus == HttpStatusCode.OK && archiveCode == Codes.Ok,
            $"读取归档失败 {archiveStatus}/{archiveCode} {archiveMessage}");
        var archiveItem = archive!.SelectMany(g => g.Items).SingleOrDefault(i => i.Id == post.Id);
        Assert.NotNull(archiveItem);
        Assert.Equal(postSlug, archiveItem!.Slug);

        // 专栏详情里的文章条目带 slug（供 /post/{slug}）
        var (colDetailStatus, colDetailCode, collectionDetail, colDetailMessage) =
            await _api.CallAsync<SeoCollectionDetail>(
                HttpMethod.Get, $"/api/collections/{collectionSlug}");
        Assert.True(colDetailStatus == HttpStatusCode.OK && colDetailCode == Codes.Ok,
            $"读取专栏详情失败 {colDetailStatus}/{colDetailCode} {colDetailMessage}");
        var collectionPost = collectionDetail!.Posts.SingleOrDefault(p => p.Id == post.Id);
        Assert.NotNull(collectionPost);
        Assert.Equal(postSlug, collectionPost!.Slug);
    }

    // ------------------------------------------------------------------ 分类 / 标签 slug

    [Fact]
    public async Task 分类_slug自动fallback_显式规范化与唯一校验_按slug读取()
    {
        var admin = await AdminAsync();

        // 留空 → 确定性 fallback
        var auto = await SeoTestSupport.CreateCategoryAsync(_api, admin, name: $"自动分类-{Guid.NewGuid():N}");
        Assert.Equal($"category-{auto.Id:N}"[..21], auto.Slug);
        Assert.Matches("^category-[0-9a-f]{12}$", auto.Slug);

        // 显式 slug：去空白 + 小写
        var rawSlug = $"Tech-Cat-{Guid.NewGuid():N}";
        var explicitCat = await SeoTestSupport.CreateCategoryAsync(_api, admin, name: $"显式分类-{Guid.NewGuid():N}", slug: $"  {rawSlug}  ");
        Assert.Equal(rawSlug.ToLowerInvariant(), explicitCat.Slug);

        // 重复显式 slug → 4003
        var (dupStatus, dupCode, _, dupMessage) = await _api.CallAsync<SeoCategory>(
            HttpMethod.Post, "/api/categories", admin,
            new { name = $"重复分类-{Guid.NewGuid():N}", slug = explicitCat.Slug });
        Assert.Equal(HttpStatusCode.BadRequest, dupStatus);
        Assert.Equal(Codes.DuplicateResource, dupCode);
        Assert.Contains("分类 slug", dupMessage);
        Assert.Contains("已被占用", dupMessage);

        // 非法显式 slug → 4001
        var (badStatus, badCode, _, badMessage) = await _api.CallAsync<SeoCategory>(
            HttpMethod.Post, "/api/categories", admin,
            new { name = $"非法分类-{Guid.NewGuid():N}", slug = "Bad Slug!" });
        Assert.Equal(HttpStatusCode.BadRequest, badStatus);
        Assert.Equal(Codes.InvalidArgument, badCode);
        Assert.Contains("分类 slug", badMessage);

        // 按 slug 读取（匿名，公开只读）
        var bySlug = await _api.CallAsync<SeoCategory>(
            HttpMethod.Get, $"/api/categories/by-slug/{explicitCat.Slug}");
        Assert.Equal(HttpStatusCode.OK, bySlug.Status);
        Assert.Equal(explicitCat.Slug, bySlug.Data!.Slug);
        Assert.Equal(explicitCat.Name, bySlug.Data.Name);

        var missing = await _api.CallAsync<SeoCategory>(
            HttpMethod.Get, $"/api/categories/by-slug/no-such-category-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);

        // 更新不传 slug → 保留；显式改成新 slug → 生效，旧 slug 404
        var (keepStatus, keepCode, keepData, keepMessage) = await _api.CallAsync<SeoCategory>(
            HttpMethod.Put, $"/api/categories/{explicitCat.Id}", admin,
            new { name = explicitCat.Name, version = explicitCat.Version });
        Assert.True(keepStatus == HttpStatusCode.OK && keepCode == Codes.Ok,
            $"不传 slug 更新分类失败 {keepStatus}/{keepCode} {keepMessage}");
        Assert.Equal(explicitCat.Slug, keepData!.Slug);

        var newSlug = $"renamed-cat-{Guid.NewGuid():N}";
        var (renameStatus, renameCode, renameData, renameMessage) = await _api.CallAsync<SeoCategory>(
            HttpMethod.Put, $"/api/categories/{explicitCat.Id}", admin,
            new { name = explicitCat.Name, version = keepData.Version, slug = newSlug });
        Assert.True(renameStatus == HttpStatusCode.OK && renameCode == Codes.Ok,
            $"改分类 slug 失败 {renameStatus}/{renameCode} {renameMessage}");
        Assert.Equal(newSlug, renameData!.Slug);

        var oldLookup = await _api.CallAsync<SeoCategory>(
            HttpMethod.Get, $"/api/categories/by-slug/{explicitCat.Slug}");
        Assert.Equal(HttpStatusCode.NotFound, oldLookup.Status);

        var newLookup = await _api.CallAsync<SeoCategory>(
            HttpMethod.Get, $"/api/categories/by-slug/{newSlug}");
        Assert.Equal(HttpStatusCode.OK, newLookup.Status);
        Assert.Equal(newSlug, newLookup.Data!.Slug);
    }

    [Fact]
    public async Task 标签_slug自动fallback_显式唯一校验_按slug读取()
    {
        var admin = await AdminAsync();

        var auto = await SeoTestSupport.CreateTagAsync(_api, admin, name: $"自动标签-{Guid.NewGuid():N}");
        Assert.Equal($"tag-{auto.Id:N}"[..16], auto.Slug);
        Assert.Matches("^tag-[0-9a-f]{12}$", auto.Slug);

        var explicitSlug = $"explicit-tag-{Guid.NewGuid():N}";
        var explicitTag = await SeoTestSupport.CreateTagAsync(
            _api, admin, name: $"显式标签-{Guid.NewGuid():N}", slug: explicitSlug);

        var (dupStatus, dupCode, _, dupMessage) = await _api.CallAsync<SeoTag>(
            HttpMethod.Post, "/api/tags", admin,
            new { name = $"重复标签-{Guid.NewGuid():N}", slug = explicitTag.Slug });
        Assert.Equal(HttpStatusCode.BadRequest, dupStatus);
        Assert.Equal(Codes.DuplicateResource, dupCode);
        Assert.Contains("标签 slug", dupMessage);

        var (badStatus, badCode, _, badMessage) = await _api.CallAsync<SeoTag>(
            HttpMethod.Post, "/api/tags", admin,
            new { name = $"非法标签-{Guid.NewGuid():N}", slug = "Bad Slug!" });
        Assert.Equal(HttpStatusCode.BadRequest, badStatus);
        Assert.Equal(Codes.InvalidArgument, badCode);
        Assert.Contains("标签 slug", badMessage);

        var bySlug = await _api.CallAsync<SeoTag>(
            HttpMethod.Get, $"/api/tags/by-slug/{explicitTag.Slug}");
        Assert.Equal(HttpStatusCode.OK, bySlug.Status);
        Assert.Equal(explicitTag.Slug, bySlug.Data!.Slug);
        Assert.Equal(explicitTag.Name, bySlug.Data.Name);

        var missing = await _api.CallAsync<SeoTag>(
            HttpMethod.Get, $"/api/tags/by-slug/no-such-tag-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);

        // 更新不传 slug 保留原值
        var (keepStatus, keepCode, keepData, keepMessage) = await _api.CallAsync<SeoTag>(
            HttpMethod.Put, $"/api/tags/{explicitTag.Id}", admin,
            new { name = explicitTag.Name, version = explicitTag.Version });
        Assert.True(keepStatus == HttpStatusCode.OK && keepCode == Codes.Ok,
            $"不传 slug 更新标签失败 {keepStatus}/{keepCode} {keepMessage}");
        Assert.Equal(explicitTag.Slug, keepData!.Slug);
    }

    // ------------------------------------------------------------------ 后台回填权限/未配置

    [Fact]
    public async Task 后台回填_匿名401_作者403_管理员未配置Key时明确4002()
    {
        // 匿名 → 401
        var anon = await _api.CallAsync<SeoBackfillResult>(
            HttpMethod.Post, "/api/admin/seo/backfill-slugs");
        Assert.Equal(HttpStatusCode.Unauthorized, anon.Status);
        Assert.Equal(Codes.Unauthorized, anon.Code);

        // Author → 403（AdminOnly）
        var authorToken = await CreateAuthorAndLoginAsync("seo-backfill");
        var author = await _api.CallAsync<SeoBackfillResult>(
            HttpMethod.Post, "/api/admin/seo/backfill-slugs", authorToken);
        Assert.Equal(HttpStatusCode.Forbidden, author.Status);
        Assert.Equal(Codes.Forbidden, author.Code);

        // Admin，但测试环境没有配置 DeepSeek Key → 明确错误，不伪装成功、不返回 200
        var admin = await AdminAsync();
        var missingKey = await _api.CallAsync<SeoBackfillResult>(
            HttpMethod.Post, "/api/admin/seo/backfill-slugs", admin);
        Assert.Equal(HttpStatusCode.BadRequest, missingKey.Status);
        Assert.Equal(Codes.BusinessRule, missingKey.Code);
        Assert.Contains("DeepSeek", missingKey.Message);
        Assert.Null(missingKey.Data);
    }

    [Fact]
    public async Task 后台回填_limit非法_应4001()
    {
        var admin = await AdminAsync();

        // 先通过 limit 校验（4001），再走到缺 Key（4002）—— 断言不会被误当成配置错误
        var res = await _api.CallAsync<SeoBackfillResult>(
            HttpMethod.Post, "/api/admin/seo/backfill-slugs?limit=0", admin);

        Assert.Equal(HttpStatusCode.BadRequest, res.Status);
        Assert.Equal(Codes.InvalidArgument, res.Code);
    }

    // ------------------------------------------------------------------ 辅助

    private Task<(HttpStatusCode Status, int Code, SeoPostDetail? Data, string Message)> UpdatePostAsync(
        string token, SeoPostDetail post, string? slug, string? seoTitle = null,
        string? metaDescription = null, string? ogImage = null)
    {
        return _api.CallAsync<SeoPostDetail>(HttpMethod.Put, $"/api/posts/{post.Id}", token, new
        {
            title = post.Title,
            content = "更新后的正文",
            summary = (string?)null,
            coverImage = "",
            categoryId = (Guid?)null,
            tagIds = Array.Empty<Guid>(),
            collectionIds = Array.Empty<Guid>(),
            version = post.Version,
            slug,
            seoTitle,
            metaDescription,
            ogImage,
        });
    }

    private async Task<int> ViewCountInDatabaseAsync(Guid postId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        return await db.Posts.AsNoTracking().Where(p => p.Id == postId).Select(p => p.ViewCount).FirstAsync();
    }

    private async Task<string> CreateAuthorAndLoginAsync(string prefix)
    {
        var admin = await AdminAsync();
        var email = $"{prefix}-{Guid.NewGuid():N}@example.com";
        const string password = "Author@12345";

        var (status, code, _, message) = await _api.CallAsync<object>(
            HttpMethod.Post, "/api/users", admin,
            new { email, password, role = "Author", authorId = (Guid?)null });

        Assert.True(status == HttpStatusCode.OK && code == Codes.Ok,
            $"创建测试作者失败 status={status} code={code} message={message}");

        return await _api.LoginAsync(email, password);
    }
}
