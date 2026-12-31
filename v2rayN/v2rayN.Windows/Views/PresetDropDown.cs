using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace v2rayN.Views;

/// <summary>
/// SaeidP Sp7: the compact AMOLED ▾ menu behind the preset buttons of the Windows Aether editor and the Cloudflare
/// dialMode dialog. Its first item is always "Auto / Off — leave blank", which clears the field, so the default of
/// every field is unchanged unless a value is picked; a tick marks the value the field holds now. The picked value
/// goes straight into the field, which stays free to edit.
/// </summary>
public static class PresetDropDown
{
    private const string HeldMark = "✓ ";

    /// <summary>
    /// Opens the menu under <paramref name="anchor" /> with the "Auto / Off" item, the <paramref name="picks" /> in
    /// order, and, when given, "More from GitHub presets…" at the end (the live list with its refresh).
    /// </summary>
    public static void Show(
        Button anchor,
        IReadOnlyList<AetherPresetPick> picks,
        string? currentValue,
        Action<string> apply,
        Func<Task>? moreFromGitHub = null)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            Style = (Style)anchor.FindResource("DefContextMenu"),
        };
        var current = (currentValue ?? string.Empty).Trim();

        var auto = new MenuItem { Header = Mark(current.Length == 0, ResUI.TbPresetAuto) };
        auto.Click += (_, _) => apply(string.Empty);
        menu.Items.Add(auto);
        menu.Items.Add(new Separator());

        foreach (var pick in picks)
        {
            var held = string.Equals(current, pick.Value, StringComparison.OrdinalIgnoreCase);
            var item = new MenuItem { Header = Mark(held, pick.Label) };
            if (pick.Hint.IsNotEmpty())
            {
                item.ToolTip = pick.Hint;
            }
            var value = pick.Value;
            item.Click += (_, _) => apply(value);
            menu.Items.Add(item);
        }

        if (moreFromGitHub != null)
        {
            menu.Items.Add(new Separator());
            var more = new MenuItem { Header = ResUI.TbPresetMore };
            more.Click += async (_, _) => await moreFromGitHub();
            menu.Items.Add(more);
        }
        menu.IsOpen = true;
    }

    private static string Mark(bool held, string label)
    {
        return held ? HeldMark + label : label;
    }
}
