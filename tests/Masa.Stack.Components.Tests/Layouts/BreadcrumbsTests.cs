using Masa.Stack.Components.Layouts;
using Xunit;

namespace Masa.Stack.Components.Tests.Layouts;

/// <summary>
/// 回归：<see cref="Breadcrumbs.GetIntersection"/> 曾用两者长度的较大值做循环上界、同时索引两个字符串，
/// 一个路径是另一个的前缀时（如 <c>/job</c> 与 <c>/job/1</c>）直接 <see cref="IndexOutOfRangeException"/>，
/// 带自定义 <c>MatchPattern</c> 的菜单项匹配到更长 URL 时面包屑渲染崩溃。
/// </summary>
public sealed class BreadcrumbsTests
{
    [Theory]
    [InlineData("/job", "/job/1", "/job")]                                // 前缀：原先越界的场景
    [InlineData("/job/1", "/job", "/job")]                                // 前缀，方向相反
    [InlineData("/products/list", "/products/details/42", "/products/")]  // 中途分叉，返回公共前缀
    [InlineData("/a/b", "/x/y", "/")]                                      // 首段就不同，仅共享开头的 "/"
    [InlineData("a/1", "b/2", "")]                                         // 首字符就不同：无公共前缀
    public void GetIntersection_ReturnsCommonPrefix(string left, string right, string expected)
    {
        Assert.Equal(expected, Breadcrumbs.GetIntersection(left, right));
    }

    [Fact]
    public void GetIntersection_IgnoresCase_AndKeepsOriginalCasingOfLeft()
    {
        // 大小写不敏感地找公共前缀；返回值保留 left 的原始大小写，
        // 调用方以 OrdinalIgnoreCase 做 Replace，两种大小写都能裁掉。
        Assert.Equal("/Products/", Breadcrumbs.GetIntersection("/Products/List", "/products/details"));
    }

    [Fact]
    public void GetIntersection_IdenticalPaths_ReturnThePathItself()
    {
        // 忽略大小写后完全相同（调用方用大小写敏感比较保证了二者不严格相等）时，
        // 公共前缀就是路径本身，extra 为空串——与无 MatchPattern 分支的裁剪结果一致。
        Assert.Equal("/job", Breadcrumbs.GetIntersection("/job", "/Job"));
    }
}
