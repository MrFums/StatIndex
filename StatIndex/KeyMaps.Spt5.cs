using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using JsonType;

namespace StatIndex
{
    // SPT 5.0: one list per map. A raid only adds to the shipped list (modded maps and locks).
    internal static partial class KeyMaps
    {
        private sealed class Saved
        {
            public string game { get; set; }
            public Dictionary<string, string[]> maps { get; set; }
        }

        // Unity's own version only says 1.0
        private static readonly string GameVersion = FileVersionInfo.GetVersionInfo(BepInEx.Paths.ExecutablePath).FileVersion ?? "";

        // map id -> extra key ids found in raids
        private static readonly Dictionary<string, HashSet<string>> Learned = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        public static void Load()
        {
            try
            {
                string file = Path.Combine(Shipped.Folder, LearnedFile);
                if (File.Exists(file))
                {
                    var saved = Interop.ReadJson<Saved>(File.ReadAllText(file));
                    // another game version has other locks, and the shipped list is newer than that file
                    if (saved?.maps != null && saved.game == GameVersion)
                        foreach (var pair in saved.maps)
                            Learned[pair.Key] = Ids(pair.Value);
                }
            }
            catch (Exception)
            {
                Plugin.Log.LogInfo($"{LearnedFile} isn't from this version, starting it again");
            }
            Rebuild();
        }

        private static void Rebuild()
        {
            var maps = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in Shipped.Maps) maps[pair.Key] = Ids(pair.Value);
            foreach (var map in Learned)
                foreach (string key in map.Value)
                    Add(maps, key, map.Key);
            _maps = maps;
            Version++;
        }

        private static bool IsOpen(LocationSettings.Location location) => location.Enabled && !location.Locked;

        private static IEnumerable<string> AskedFor(LocationSettings.Location location)
        {
            var access = location.access;
            if (access == null) yield break;
            foreach (var list in new[] { access.menu_PVE, access.menu_PVP, access.transit_PVE, access.transit_PVP })
            {
                if (list == null || list.Count == 0) continue;
                foreach (string item in list.Keys) yield return item;
            }
        }

        private static bool IsKey(string id) => Catalog.ById.TryGetValue(id, out var item) && item.IsKey;

        // locked: keys that open a locked lock. spare: keys whose lock was open or turned them down.
        public static void Learn(string map, HashSet<string> locked, HashSet<string> spare)
        {
            // some objects carry a word instead of a key id ("Use" on Labs)
            locked.RemoveWhere(id => !IsKey(id));
            spare.RemoveWhere(id => !IsKey(id));
            var shipped = new HashSet<string>(Shipped.Maps.Where(p => p.Value.Contains(map, StringComparer.OrdinalIgnoreCase)).Select(p => p.Key),
                StringComparer.OrdinalIgnoreCase);
            // a door this raid happened to open still counts, unless the shipped list already places its key
            var extra = Ids(locked.Concat(spare.Where(key => !Shipped.Maps.ContainsKey(key))).Where(key => !shipped.Contains(key)));
            int unseen = shipped.Count(key => !locked.Contains(key) && !spare.Contains(key));
            Plugin.Log.LogInfo($"Keys used on {map}: {locked.Count} for locked locks, {spare.Count} for open ones; "
                               + $"{extra.Count} not in the shipped list, {unseen} of its {shipped.Count} not seen"
                               + (extra.Count > 0 ? ". New: " + string.Join(", ", extra) : ""));

            Learned.TryGetValue(map, out var known);
            if (known == null ? extra.Count == 0 : known.SetEquals(extra)) return;
            if (extra.Count > 0) Learned[map] = extra;
            else Learned.Remove(map);
            Rebuild();
            try
            {
                var saved = new Saved
                {
                    game = GameVersion,
                    maps = Learned.ToDictionary(p => p.Key, p => p.Value.OrderBy(k => k, StringComparer.Ordinal).ToArray())
                };
                File.WriteAllText(Path.Combine(Shipped.Folder, LearnedFile), Interop.WriteJson(saved));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Couldn't save {LearnedFile}: {e}");
            }
        }
    }
}
