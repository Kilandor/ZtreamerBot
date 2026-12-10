using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using ZeepSDK.Settings;
using ZeepSDK.Settings.Drawers;

namespace ZtreamerBot;

/// <summary>
/// Shows the mod's settings in a fixed order. ZeepSDK sorts a section's entries alphabetically and
/// has no order setting, so this takes its default drawers and reorders them: sections and entries
/// follow the order of the list given, and anything not in the list keeps its place after them.
/// </summary>
internal static class SettingsLayout
{
    internal static IEnumerable<IZeepSettingsDrawer> Build(ModSettingsDrawerBuildContext context, IList<ConfigEntryBase> order)
    {
        var sections = order.Select(e => e.Definition.Section).Distinct().ToList();
        foreach (string section in context.EntriesBySection.Keys)
        {
            if (!sections.Contains(section))
                sections.Add(section);
        }

        foreach (string section in sections)
        {
            if (!context.EntriesBySection.ContainsKey(section))
                continue;
            foreach (IZeepSettingsDrawer drawer in Reorder(context.CreateSectionDrawers(section).ToList(), order))
                yield return drawer;
        }
    }

    // A section's default drawers are: header, then for each entry its row and a separator, then spacing.
    private static IEnumerable<IZeepSettingsDrawer> Reorder(List<IZeepSettingsDrawer> drawers, IList<ConfigEntryBase> order)
    {
        var head = new List<IZeepSettingsDrawer>();
        var rows = new List<List<IZeepSettingsDrawer>>();
        var tail = new List<IZeepSettingsDrawer>();

        foreach (IZeepSettingsDrawer drawer in drawers)
        {
            if (drawer is ZeepSettingsEntryDrawer)
                rows.Add(new List<IZeepSettingsDrawer> { drawer });
            else if (rows.Count == 0)
                head.Add(drawer);
            else if (drawer is ZeepSettingsSeparatorDrawer && rows[rows.Count - 1].Count == 1)
                rows[rows.Count - 1].Add(drawer);
            else
                tail.Add(drawer);
        }

        int Rank(List<IZeepSettingsDrawer> row)
        {
            int index = order.IndexOf(((ZeepSettingsEntryDrawer)row[0]).ConfigEntry);
            return index < 0 ? int.MaxValue : index;
        }

        // OrderBy is stable, so rows not in the list keep ZeepSDK's order.
        return head.Concat(rows.OrderBy(Rank).SelectMany(r => r)).Concat(tail);
    }
}
