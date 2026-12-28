using System.Text.RegularExpressions;
using Blog.Application.Common;
using Blog.Application.Common.Exceptions;

namespace Blog.Tests.Unit;

/// <summary>
/// slug 规则单元测试：规范化、字符集校验、长度边界、确定性 fallback 判定、DeepSeek 输出清洗、
/// 自动唯一化（-2/-3…）。与集成测试（端点层 4001/4003）互补。
/// </summary>
public sealed class SlugRulesTests
{
    // ------------------------------------------------------------------ 规范化与校验

    [Theory]
    [InlineData("  Hello-World  ", "hello-world")]
    [InlineData("ABC", "abc")]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    public void Normalize_去首尾空白并转小写(string? input, string expected)
    {
        Assert.Equal(expected, SlugRules.Normalize(input));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("hello-world")]
    [InlineData("post-0123456789ab")]
    [InlineData("a1-b2-c3")]
    [InlineData("x")]
    public void 合法slug_放行(string slug)
    {
        Assert.True(SlugRules.IsValid(slug), $"应合法：{slug}");
        Assert.Equal(slug, SlugRules.ValidateExplicit(slug, "文章 slug"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("hello_world")]
    [InlineData("hello world")]
    [InlineData("-hello")]
    [InlineData("hello-")]
    [InlineData("hello--world")]
    [InlineData("hello/world")]
    [InlineData("hello.world")]
    [InlineData("中文")]
    [InlineData("hello-world-")]
    public void 非法slug_拒绝(string slug)
    {
        Assert.False(SlugRules.IsValid(SlugRules.Normalize(slug)));
        var ex = Assert.Throws<BusinessException>(() => SlugRules.ValidateExplicit(slug, "文章 slug"));
        Assert.Equal(ErrorCodes.InvalidArgument, ex.Code);
        Assert.Contains("文章 slug", ex.Message);
    }

    [Fact]
    public void IsValid_不做规范化_大写原样判定为非法()
    {
        // 规范化（转小写）由 Normalize/ValidateExplicit 负责；IsValid 只做形状判断
        Assert.False(SlugRules.IsValid("Hello-World"));
        Assert.True(SlugRules.IsValid(SlugRules.Normalize("Hello-World")));
    }

    [Fact]
    public void 长度边界_恰好200放行_201拒绝()
    {
        var ok = new string('a', SlugRules.MaxLength);
        Assert.True(SlugRules.IsValid(ok));

        var bad = new string('a', SlugRules.MaxLength + 1);
        Assert.False(SlugRules.IsValid(bad));
        var ex = Assert.Throws<BusinessException>(() => SlugRules.ValidateExplicit(bad, "文章 slug"));
        Assert.Equal(ErrorCodes.InvalidArgument, ex.Code);
        Assert.Contains("200", ex.Message);
    }

    [Fact]
    public void ValidateExplicit_先规范化再校验()
    {
        Assert.Equal("hello-world", SlugRules.ValidateExplicit("  Hello-World  ", "文章 slug"));
    }

    // ------------------------------------------------------------------ fallback

    [Fact]
    public void Fallback_取Id前12位hex()
    {
        var id = Guid.Parse("6f2a1b3c-0000-0000-0000-000000000001");
        Assert.Equal("post-6f2a1b3c0000", SlugRules.Fallback("post", id));
        Assert.Equal("category-6f2a1b3c0000", SlugRules.Fallback("category", id));
        Assert.Equal("tag-6f2a1b3c0000", SlugRules.Fallback("tag", id));
    }

    [Theory]
    [InlineData("post-0123456789ab", "post", true)]
    [InlineData("post-0123456789ab-2", "post", true)]
    [InlineData("POST-0123456789AB", "post", true)] // 归一化后小写判定
    [InlineData("post-0123456789a", "post", false)]
    [InlineData("post-0123456789abc", "post", false)]
    [InlineData("post-xyzxyzxyzxyz", "post", false)]
    [InlineData("category-0123456789ab", "post", false)]
    [InlineData("category-0123456789ab", "category", true)]
    [InlineData("tag-0123456789ab", "tag", true)]
    [InlineData("my-post", "post", false)]
    public void IsFallback_只识别占位形态(string slug, string prefix, bool expected)
    {
        Assert.Equal(expected, SlugRules.IsFallback(slug, prefix));
    }

    [Theory]
    [InlineData("post-0123456789ab", "post", true)]
    [InlineData("post-0123456789ab-2", "post", true)]
    [InlineData("  POST-0123456789AB  ", "post", true)] // 归一化（Trim + 小写）后判定
    [InlineData("post-0123456789a", "post", false)]
    [InlineData("post-0123456789abc", "post", false)]
    [InlineData("post-0123456789ab-2x", "post", false)]
    [InlineData("post-0123456789ab-", "post", false)]
    [InlineData("post-xyzxyzxyzxyz", "post", false)]
    [InlineData("post-guide", "post", false)] // 人工 slug 不能被前缀误伤
    [InlineData("category-0123456789ab", "category", true)]
    [InlineData("tag-0123456789ab-1000", "tag", true)]
    [InlineData("tag-0123456789ab", "post", false)]
    public void FallbackRegexPattern_与IsFallback等价(string slug, string prefix, bool expected)
    {
        var normalized = SlugRules.Normalize(slug);
        var pattern = new Regex(SlugRules.FallbackRegexPattern(prefix));

        Assert.Equal(expected, pattern.IsMatch(normalized));
        Assert.Equal(expected, SlugRules.IsFallback(slug, prefix));
    }

    // ------------------------------------------------------------------ DeepSeek 输出清洗

    [Theory]
    [InlineData("  Hello World!  ", "hello-world")]
    [InlineData("```\nHow to Learn C#\n```", "how-to-learn-c")]
    [InlineData("```text\nmy-slug\n```", "my-slug")]
    [InlineData("slug: my-cool-post", "my-cool-post")]
    [InlineData("Slug：my-cool-post", "my-cool-post")]
    [InlineData("\"quoted-slug\"", "quoted-slug")]
    [InlineData("`code-slug`", "code-slug")]
    [InlineData("a  b__c--d", "a-b-c-d")]
    public void CleanGenerated_提取并清洗为合法slug(string raw, string expected)
    {
        Assert.Equal(expected, SlugRules.CleanGenerated(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("中文标题")]
    [InlineData("纯中文，没有英文")]
    public void CleanGenerated_没有可用英文时返回空串(string? raw)
    {
        Assert.Equal(string.Empty, SlugRules.CleanGenerated(raw));
    }

    [Fact]
    public void CleanGenerated_超长输出被截断且仍合法()
    {
        var raw = string.Join("-", Enumerable.Repeat("segment", 30));
        var cleaned = SlugRules.CleanGenerated(raw);

        Assert.True(SlugRules.IsValid(cleaned), $"清洗结果应合法：{cleaned}");
        Assert.True(cleaned.Length <= SlugRules.GeneratedMaxLength, $"应截断到 {SlugRules.GeneratedMaxLength}，实际 {cleaned.Length}");
        Assert.DoesNotContain("--", cleaned);
        Assert.False(cleaned.EndsWith('-'));
    }

    // ------------------------------------------------------------------ 自动唯一化

    [Fact]
    public async Task EnsureUnique_无冲突_原样返回()
    {
        var result = await SlugRules.EnsureUniqueAsync("hello-world", _ => Task.FromResult(false));
        Assert.Equal("hello-world", result);
    }

    [Fact]
    public async Task EnsureUnique_冲突时依次追加2和3()
    {
        var taken = new HashSet<string> { "hello-world", "hello-world-2" };

        var result = await SlugRules.EnsureUniqueAsync("hello-world", slug => Task.FromResult(taken.Contains(slug)));

        Assert.Equal("hello-world-3", result);
    }

    [Fact]
    public async Task EnsureUnique_接近长度上限时截断基础部分_结果仍不超长()
    {
        var longBase = new string('a', SlugRules.MaxLength);
        var taken = new HashSet<string> { longBase };

        var result = await SlugRules.EnsureUniqueAsync(longBase, slug => Task.FromResult(taken.Contains(slug)));

        Assert.Equal(SlugRules.MaxLength, result.Length);
        Assert.EndsWith("-2", result);
        Assert.True(SlugRules.IsValid(result));
    }
}
