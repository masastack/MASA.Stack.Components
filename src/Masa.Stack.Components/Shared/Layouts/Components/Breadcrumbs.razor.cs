using System.Web;

namespace Masa.Stack.Components.Layouts
{
    public partial class Breadcrumbs : MasaComponentBase
    {
        [Inject] private ILogger<Breadcrumbs> Logger { get; set; } = null!;
        
        [Parameter, EditorRequired] public List<Nav> FlattenedNavs { get; set; } = new();

        /// <summary>
        /// 微前端（<c>microFrontend: true</c>）时在面包屑路径最前增加当前模块项目展示名。
        /// </summary>
        [Parameter] public bool PrependModuleProjectBreadcrumb { get; set; }

        [Parameter] public string? ModuleProjectDisplayName { get; set; }

        private List<Nav>? _previousFlattenedNavs;
        private bool _previousPrependModuleProjectBreadcrumb;
        private string? _previousModuleProjectDisplayName;
        private string? _prevLocation;
        private Action? _updateLastBreadcrumb;

        protected override void OnInitialized()
        {
            base.OnInitialized();

            _prevLocation = NavigationManager.Uri;
            NavigationManager.LocationChanged += NavigationManagerOnLocationChanged;
        }

        protected override void OnParametersSet()
        {
            base.OnParametersSet();

            if (_previousFlattenedNavs != FlattenedNavs
                || _previousPrependModuleProjectBreadcrumb != PrependModuleProjectBreadcrumb
                || _previousModuleProjectDisplayName != ModuleProjectDisplayName)
            {
                _previousFlattenedNavs = FlattenedNavs;
                _previousPrependModuleProjectBreadcrumb = PrependModuleProjectBreadcrumb;
                _previousModuleProjectDisplayName = ModuleProjectDisplayName;
                UpdateItems();
            }
        }

        private void NavigationManagerOnLocationChanged(object? sender, LocationChangedEventArgs e)
        {
            _prevLocation = e.Location;
            UpdateItems();

            InvokeAsync(StateHasChanged);
        }

        private void UpdateItems()
        {
            Items = new();

            var absolutePath = GetNormalizedAbsolutePath(NavigationManager.Uri, NavigationManager.ProjectPrefix);
            var matchedNavs = FlattenedNavs.Where(n =>
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(n.Url) || n.HasChildren)
                    {
                        return false;
                    }

                    if (!string.IsNullOrWhiteSpace(n.MatchPattern))
                    {
                        return Regex.IsMatch(absolutePath, n.MatchPattern, RegexOptions.IgnoreCase);
                    }

                    if (n.Exact)
                    {
                        return n.Url.Equals(absolutePath, StringComparison.OrdinalIgnoreCase);
                    }

                    return Regex.IsMatch(absolutePath, $"^/?{n.Url}($|/[^/]?)", RegexOptions.IgnoreCase);
                }
                catch (RegexParseException e)
                {
                    Logger.LogError(e, "Invalid regular expression pattern: {MatchPattern}", n.MatchPattern);
                    return false;
                }
            }).ToList();

            if (matchedNavs.Count == 0)
            {
                return;
            }

            var currentNav = matchedNavs.Count == 1
                ? matchedNavs[0]
                : matchedNavs.OrderByDescending(n => n.Url!.Split("/").Length).First();

            string? extra = null;

            if (currentNav.Url != absolutePath)
            {
                if (!string.IsNullOrWhiteSpace(currentNav.MatchPattern))
                {
                    var intersection = GetIntersection(currentNav.Url!, absolutePath);
                    extra = absolutePath.Replace(intersection, "", StringComparison.OrdinalIgnoreCase);
                }
                else
                {
                    extra = absolutePath.Replace(currentNav.Url!, string.Empty, StringComparison.OrdinalIgnoreCase);
                    extra = extra.Trim('/');
                }
            }

            if (currentNav.ParentCode != null)
            {
                var parents = GetParents(currentNav.ParentCode);

                Items.AddRange(parents.Select(n => new BreadcrumbItem()
                {
                    Exact = true,
                    Href = n.ChildUrl,
                    Text = n.Name
                }).ToList());
            }

            Items.Add(new BreadcrumbItem()
            {
                Exact = true,
                Href = currentNav.Url,
                Text = currentNav.Name
            });

            if (extra != null)
            {
                Items.Add(new BreadcrumbItem()
                {
                    Text = HttpUtility.UrlDecode(extra)
                });
            }

            if (PrependModuleProjectBreadcrumb && !string.IsNullOrWhiteSpace(ModuleProjectDisplayName))
            {
                Items.Insert(0, new BreadcrumbItem()
                {
                    Exact = true,
                    Text = ModuleProjectDisplayName,
                    Href = null
                });
            }

            if (_updateLastBreadcrumb != null)
            {
                _updateLastBreadcrumb();
                _updateLastBreadcrumb = null;
            }
        }

        internal void ReplaceLastBreadcrumb(string text)
        {
            if (_prevLocation == NavigationManager.Uri && Items.Count > 0)
            {
                Items.Last().Text = text;
                StateHasChanged();
            }
            else
            {
                _updateLastBreadcrumb = () => Items.Last().Text = text;
            }
        }

        internal void UpdateBreadcrumbs(Action<List<BreadcrumbItem>> configure)
        {
            if (_prevLocation == NavigationManager.Uri && Items.Count > 0)
            {
                configure(Items);
                StateHasChanged();
            }
            else
            {
                _updateLastBreadcrumb = () => configure(Items);
            }
        }

        private List<BreadcrumbItem> Items { get; set; } = new();

        /// <summary>
        /// 取两个路径的公共前缀（忽略大小写），用于把 MatchPattern 匹配到的长路径裁掉菜单 URL 的公共部分。
        /// </summary>
        /// <remarks>
        /// 循环上界必须取两者长度的<b>较小值</b>：一个路径是另一个的前缀时（如 <c>/job</c> 与 <c>/job/1</c>），
        /// 若用较大值，会在较短的那个字符串上索引越界抛 <see cref="IndexOutOfRangeException"/>。
        /// 此时公共前缀就是较短的那个路径本身。
        /// </remarks>
        internal static string GetIntersection(string left, string right)
        {
            var str1 = left.ToLowerInvariant();
            var str2 = right.ToLowerInvariant();
            var minLength = Math.Min(str1.Length, str2.Length);

            for (var i = 0; i < minLength; i++)
            {
                if (str1[i] == str2[i])
                {
                    continue;
                }

                return i == 0 ? string.Empty : left[..i];
            }

            // 整段比较完都没有差异：较短的那个路径就是公共前缀
            return str1.Length <= str2.Length ? left : right;
        }

        private IList<Nav> GetParents(string parentCode)
        {
            var parents = new List<Nav>();

            var found = FlattenedNavs.FirstOrDefault(nav => nav.Code == parentCode);

            if (found is not null)
            {
                if (!string.IsNullOrEmpty(found.ParentCode))
                {
                    parents.AddRange(GetParents(found.ParentCode));
                }

                parents.Add(found);
            }

            return parents;
        }

        protected override ValueTask DisposeAsyncCore()
        {
            NavigationManager.LocationChanged -= NavigationManagerOnLocationChanged;
            return base.DisposeAsyncCore();
        }

        private string GetNormalizedAbsolutePath(string uri, string? projectPrefix)
        {
            var absolutePath = new Uri(uri).AbsolutePath;
            projectPrefix = projectPrefix?.TrimEnd('/') ?? string.Empty;
            if (!string.IsNullOrEmpty(projectPrefix) && absolutePath.StartsWith(projectPrefix, StringComparison.OrdinalIgnoreCase))
            {
                absolutePath = absolutePath[projectPrefix.Length..];
                if (!absolutePath.StartsWith("/"))
                {
                    absolutePath = "/" + absolutePath;
                }
            }
            return absolutePath;
        }
    }
}