namespace ServiceLib.Models.Entities;

public class SubItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    // SaeidP S12: true while this pinned group is the selected one, so
    // the chip can highlight. Display only, never stored or serialized.
    private bool _isPinnedActive;

    [Ignore]
    [JsonIgnore]
    public bool IsPinnedActive
    {
        get => _isPinnedActive;
        set
        {
            if (_isPinnedActive == value)
            {
                return;
            }
            _isPinnedActive = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPinnedActive)));
        }
    }

    [PrimaryKey]
    public string Id { get; set; }

    public string Remarks { get; set; }

    public ESubItemType SubItemType { get; set; }

    public string Url { get; set; }

    public string MoreUrl { get; set; }

    public bool Enabled { get; set; } = true;

    public string UserAgent { get; set; } = string.Empty;

    public string? RequestHeaders { get; set; }

    public int Sort { get; set; }

    public string? Filter { get; set; }

    public int AutoUpdateInterval { get; set; }

    public long UpdateTime { get; set; }

    public string? ConvertTarget { get; set; }

    public string? PrevProfile { get; set; }

    public string? NextProfile { get; set; }

    public int? PreSocksPort { get; set; }

    public string? Memo { get; set; }

    public ECoreType? CustomCoreType { get; set; }

    public string? OverrideAddress { get; set; }

    public int? OverridePort { get; set; }

    public string? PreResolver { get; set; }

    // SaeidP (SaeidPG layer): the subscription's reversible Cloudflare dialMode
    // preset. Applies to eligible profiles of this subscription whose source is
    // none or SUBSCRIPTION; per-config PROFILE overrides are never touched.
    public bool CfDialModeEnabled { get; set; }
    public string? CfDialModeMode { get; set; }
    public string? CfDialModeIpv6 { get; set; }
    public string? CfDialModeIpv4 { get; set; }
    public string? CfDialModeDomain { get; set; }

    // SaeidP: pinned groups stay visible as chips beside the group selector.
    public bool Pinned { get; set; }

    // SaeidP S25: user category this subscription belongs to
    // (SubCategoryItem.Id); null/empty = uncategorized. Owned by the
    // category assignment paths only — AddSubItem deliberately does not
    // copy it on edit/save round-trips (like Pinned), so a stale item
    // from the subscription updater or WebAPI cannot wipe it, and a
    // subscription update never touches it.
    public string? CategoryId { get; set; }

    // SaeidP S25: display name/sort of CategoryId, filled by
    // ConfigDbQuery (SubCategoryLogic.FillDisplay); never stored.
    // CategoryName is the grouping key of the subscription lists:
    // a category name, "Uncategorized", or "" for the synthetic "All".
    private string _categoryName = SubCategoryLogic.UncategorizedName;

    [Ignore]
    [JsonIgnore]
    public string CategoryName
    {
        get => _categoryName;
        set
        {
            if (_categoryName == value)
            {
                return;
            }
            _categoryName = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CategoryName)));
        }
    }

    // SaeidP S26: the category's show/hide state, filled with
    // CategoryName/CategorySort; never stored on the sub itself. The
    // top group selector hides subs whose category is hidden (the
    // currently selected group stays visible so the closed box and
    // the active-config indicator never lose it).
    private bool _categoryHidden;

    [Ignore]
    [JsonIgnore]
    public bool CategoryHidden
    {
        get => _categoryHidden;
        set
        {
            if (_categoryHidden == value)
            {
                return;
            }
            _categoryHidden = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CategoryHidden)));
        }
    }

    // SaeidP S26: the category section's collapsed state, filled with
    // CategoryName/CategorySort; never stored on the sub itself. The
    // group header Expander binds two-way to CategoryExpanded, and
    // toggling it persists the state on the category.
    private bool _categoryCollapsed;

    [Ignore]
    [JsonIgnore]
    public bool CategoryCollapsed
    {
        get => _categoryCollapsed;
        set
        {
            if (_categoryCollapsed == value)
            {
                return;
            }
            _categoryCollapsed = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CategoryCollapsed)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CategoryExpanded)));
        }
    }

    [Ignore]
    [JsonIgnore]
    public bool CategoryExpanded
    {
        get => !_categoryCollapsed;
        set => CategoryCollapsed = !value;
    }

    // SaeidP Sp3: thin colored accent per subscription group (the 8-colour
    // palette SaeidPG 2.4.9-Spg10 uses for its group borders). Stable for a
    // given subscription id; never stored, only painted.
    private static readonly string[] GroupAccentPalette =
        ["#10B981", "#38BDF8", "#F59E0B", "#A78BFA", "#F472B6", "#22D3EE", "#FB7185", "#818CF8"];

    [Ignore]
    [JsonIgnore]
    public string GroupAccentHex
    {
        get
        {
            var key = Id ?? string.Empty;
            if (key.Length == 0)
            {
                return GroupAccentPalette[0];
            }
            uint hash = 2166136261;
            foreach (var ch in key)
            {
                hash ^= ch;
                hash *= 16777619;
            }
            return GroupAccentPalette[(int)(hash % GroupAccentPalette.Length)];
        }
    }

    private int _categorySort = SubCategoryLogic.UncategorizedSort;

    [Ignore]
    [JsonIgnore]
    public int CategorySort
    {
        get => _categorySort;
        set
        {
            if (_categorySort == value)
            {
                return;
            }
            _categorySort = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CategorySort)));
        }
    }

    // SaeidP S32: alternating section shade. Adjacent category sections
    // in the subscription lists get two subtle background shades (base /
    // slightly darker-or-lighter overlay, never distinct colours) so he
    // can see where one category ends and the next begins among ~190
    // subscriptions. Filled by SubCategoryLogic.FillDisplay; never
    // stored. CategoryShadeAlt counts only sections the top dropdown
    // shows (hidden categories excluded, so hiding "Suspended CF Subs"
    // cannot leave two neighbouring visible sections the same shade);
    // CategoryShadeAltAll counts every section, for subscription
    // settings where hidden categories are shown too.
    private bool _categoryShadeAlt;

    [Ignore]
    [JsonIgnore]
    public bool CategoryShadeAlt
    {
        get => _categoryShadeAlt;
        set
        {
            if (_categoryShadeAlt == value)
            {
                return;
            }
            _categoryShadeAlt = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CategoryShadeAlt)));
        }
    }

    private bool _categoryShadeAltAll;

    [Ignore]
    [JsonIgnore]
    public bool CategoryShadeAltAll
    {
        get => _categoryShadeAltAll;
        set
        {
            if (_categoryShadeAltAll == value)
            {
                return;
            }
            _categoryShadeAltAll = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CategoryShadeAltAll)));
        }
    }

    // SaeidP S9: mirror/fallback URLs for this subscription (comma or
    // newline separated), tried when the primary URL fails or returns
    // garbage. Unlike MoreUrl (extra profiles appended), a mirror is an
    // alternate source of the same subscription.
    public string? MirrorUrl { get; set; }

    // SaeidP S9: last-good update cache. LastSuccessTime is unix seconds
    // of the last update that imported profiles (or confirmed the content
    // unchanged); LastContentHash lets an unchanged response skip the
    // re-import; LastFailureReason is the most recent failure, cleared on
    // success; LastProfileCount is how many profiles the last good
    // update brought.
    public long LastSuccessTime { get; set; }

    public string? LastContentHash { get; set; }

    public string? LastFailureReason { get; set; }

    public int LastProfileCount { get; set; }

    // SaeidP: number of servers in this group, filled by the group selector; not stored.
    // S19: notifies, so a count refreshed in place after a subscription
    // add/update reaches the dropdown and the top box without a restart
    // (new subs showed 0 until the app was reopened).
    private int _serverCount;

    [Ignore]
    [JsonIgnore]
    public int ServerCount
    {
        get => _serverCount;
        set
        {
            if (_serverCount == value)
            {
                return;
            }
            _serverCount = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ServerCount)));
        }
    }
}
