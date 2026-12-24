using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using EFT;
using HarmonyLib;

namespace StatIndex
{
    // The stats of every item as text: what goes in front of its name, and what its cell shows.
    // Built by the plugin's Runner once the game has its data, so the lookup patch only reads a table.
    internal static class Names
    {
        private const string Suffix = " Name";
        private const int KeyLength = 24 + 5;

        private static Dictionary<string, string> _prefixes;
        // item template -> cell text without armor, which depends on the plates fitted
        private static Dictionary<IntPtr, (string Before, string After)> _cells = new Dictionary<IntPtr, (string, string)>();
        private static (int Items, int Keys, int Quests) _builtFrom;

        public static bool Ready => Volatile.Read(ref _prefixes) != null;

        public static void Reset() => Volatile.Write(ref _prefixes, null);

        public static void Tick()
        {
            if (!Catalog.Check()) return;
            QuestItems.Check();
            KeyMaps.Check();
            var from = (Catalog.Version, KeyMaps.Version, QuestItems.Version);
            if (Ready && from == _builtFrom) return;
            Build();
            _builtFrom = from;
            CellLines.RefreshAll();
        }

        private static void Build()
        {
            var watch = Stopwatch.StartNew();
            var prefixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var onCells = new Dictionary<IntPtr, (string, string)>();
            int ammo = 0, armor = 0, cells = 0, keys = 0, mods = 0, others = 0;
            foreach (var pair in Catalog.ByTemplate)
            {
                var item = pair.Value;
                string a = Stats.Ammo(item);
                string r = Stats.TemplateArmor(item);
                string c = Stats.Cells(item);
                string k = Stats.Keys(item);
                string m = Stats.Attachment(item);
                string q = Stats.Collector(item);
                string z = Stats.Zoom(item);
                string h = Stats.Meds(item);
                string f = Stats.Food(item);
                string g = Stats.Grenade(item);
                if (a != null) ammo++;
                if (r != null) armor++;
                if (c != null) cells++;
                if (k != null) keys++;
                if (m != null) mods++;
                if (z != null || h != null || f != null || g != null) others++;

                string name = Stats.Join(" ", On(Plugin.Ammo.OnName.Value, a), On(Plugin.Armor.OnName.Value, r),
                    On(Plugin.Containers.OnName.Value, c), On(Plugin.Keys.OnName.Value, k),
                    On(Plugin.Attachments.OnName.Value, m), On(Plugin.Scopes.OnName.Value, z), On(Plugin.Meds.OnName.Value, h),
                    On(Plugin.Food.OnName.Value, f), On(Plugin.Grenades.OnName.Value, g), On(Plugin.Collector.OnName.Value, q));
                if (name != null) prefixes[item.Id + Suffix] = name + " ";

                string before = On(Plugin.Ammo.OnCell.Value, Stats.AmmoForCell(item));
                string after = Stats.Join(Stats.CellGap, Stats.ForCell(On(Plugin.Containers.OnCell.Value, c), " slots"),
                    Stats.ForCell(On(Plugin.Keys.OnCell.Value, k)), Lines(On(Plugin.Attachments.OnCell.Value, m)),
                    Stats.ForCell(On(Plugin.Scopes.OnCell.Value, z)), Lines(On(Plugin.Meds.OnCell.Value, h)), Lines(On(Plugin.Food.OnCell.Value, f)),
                    Stats.ForCell(On(Plugin.Grenades.OnCell.Value, Stats.Grenade(item, Stats.CellGap))),
                    Stats.ForCell(On(Plugin.Collector.OnCell.Value, q)));
                if (before != null || after != null) onCells[pair.Key] = (before, after);
            }
            _cells = onCells;
            Volatile.Write(ref _prefixes, prefixes);
            Plugin.Log.LogInfo($"Name stats ready: {ammo} rounds, {armor} armor items, {cells} containers, {keys} keys, {mods} attachments, {others} scopes, meds, food and grenades ({watch.ElapsedMilliseconds} ms)");
        }

        private static string On(bool on, string text) => on ? text : null;

        private static string Lines(string text) => Stats.ForCell(text)?.Replace(" ", Stats.CellGap);

        // hot path: every locale lookup
        public static string Prefix(string key)
        {
            if (key.Length != KeyLength || !key.EndsWith(Suffix, StringComparison.Ordinal)) return null;
            var prefixes = Volatile.Read(ref _prefixes);
            return prefixes != null && prefixes.TryGetValue(key, out string prefix) ? prefix : null;
        }

        // tight: the same in fewer lines, for a one-row cell with no room below the name
        public static string OnCell(EFT.InventoryLogic.Item item, EFT.InventoryLogic.ItemController owner, out string tight)
        {
            tight = null;
            var template = item.Template;
            if (template == null) return null;
            _cells.TryGetValue(template.Pointer, out var text);
            if (!Catalog.ByTemplate.TryGetValue(template.Pointer, out var stats)) return Stats.Join(Stats.CellGap, text.Before, text.After);
            string armor = Plugin.Armor.OnCell.Value ? Stats.ForCell(Stats.ItemArmor(item, stats)) : null;
            string loaded = stats.IsMagazine && Plugin.LoadedMagazines.Value ? Stats.Loaded(item, owner) : null;
            string shown = Stats.Join(Stats.CellGap, text.Before, loaded, armor, text.After);
            if (stats.IsMod) tight = (loaded ?? shown)?.Replace(Stats.CellGap, " ");
            else if (shown != null && shown.Split('\n').Length > 2)
            {
                int last = shown.LastIndexOf(Stats.CellGap, StringComparison.Ordinal);
                tight = shown.Substring(0, last) + " " + shown.Substring(last + Stats.CellGap.Length);
            }
            return shown;
        }
    }

    // Only the returned string changes; the locale table is never modified.
    [HarmonyPatch(typeof(LocalizationManager), nameof(LocalizationManager.TryGetLocalization))]
    internal static class TryGetLocalizationPatch
    {
        [HarmonyPostfix]
        private static void Postfix(string id, bool __result, ref string localizedValue)
        {
            if (!__result || id == null) return;
            try
            {
                string prefix = Names.Prefix(id);
                if (prefix != null) localizedValue = prefix + localizedValue;
            }
            catch (Exception e)
            {
                Errors.Log(e);
            }
        }
    }
}
