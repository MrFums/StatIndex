using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using EFT;
using JsonType;

namespace StatIndex
{
    // Which map a key is for. Locks live in the map scenes, which the server knows nothing about, so:
    // - statindex-data.json: every map's locks, read from the game files by tools/build_data.py
    // - learned-locks.json: what the last raid on each map had on top of that (modded maps and locks)
    // Map names, open maps and the items a map asks for at the door come from the server's location list.
    internal static class KeyMaps
    {
        private const string LearnedFile = "learned-locks.json";
        private const string CaseWord = "CASE";
        private const string QuestWord = "QUEST";
        private const string NoUseWord = "NO USE";
        private const string LetterVowels = "AEIOUY";

        private sealed class Saved
        {
            public string game { get; set; }
            public Dictionary<string, string[]> maps { get; set; }
        }

        // Unity's own version only says 1.0
        private static readonly string GameVersion = FileVersionInfo.GetVersionInfo(BepInEx.Paths.ExecutablePath).FileVersion ?? "";
        private static readonly JsonSerializerOptions Indented = new JsonSerializerOptions { WriteIndented = true };

        // map id -> extra key ids found in raids
        private static readonly Dictionary<string, HashSet<string>> Learned = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        // key id -> map ids, both lists together
        private static Dictionary<string, HashSet<string>> _maps = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        // map id -> code; null until the location list arrives
        private static Dictionary<string, string> _codes;
        private static HashSet<string> _open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // item id -> maps that ask for it at the door (Labs keycard)
        private static Dictionary<string, HashSet<string>> _entry = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        private static LocationSettings _source;
        private static int _count;
        private static string _shown;

        public static int Version { get; private set; }

        public static bool Knows(string map) => _codes != null && !string.IsNullOrEmpty(map) && _codes.ContainsKey(map);

        public static void Load()
        {
            try
            {
                string file = Path.Combine(Shipped.Folder, LearnedFile);
                if (File.Exists(file))
                {
                    var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(file));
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

        private static HashSet<string> Ids(IEnumerable<string> ids) =>
            new HashSet<string>((ids ?? Array.Empty<string>()).Where(id => !string.IsNullOrEmpty(id)), StringComparer.OrdinalIgnoreCase);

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

        private static void Add(Dictionary<string, HashSet<string>> to, string id, string map)
        {
            if (!to.TryGetValue(id, out var set)) to[id] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            set.Add(map);
        }

        // Null until the location list arrives, so nothing reads NO USE early.
        public static string ForKey(string id)
        {
            if (_codes == null) return null;
            IEnumerable<string> maps = _maps.TryGetValue(id, out var locks) ? locks : Enumerable.Empty<string>();
            if (_entry.TryGetValue(id, out var into)) maps = maps.Concat(into);
            string codes = Codes(maps);
            if (codes != null) return codes;
            if (Catalog.CaseKeys.Contains(id)) return CaseWord;
            return QuestItems.Wants(id) ? QuestWord : NoUseWord;
        }

        public static string EntryTo(string id) => _codes != null && _entry.TryGetValue(id, out var into) ? Codes(into) : null;

        // Open maps, or the closed ones when it's on no open map.
        private static string Codes(IEnumerable<string> maps)
        {
            var all = maps.Where(_codes.ContainsKey).ToList();
            var open = all.Where(_open.Contains).ToList();
            var codes = (open.Count > 0 ? open : all).Select(map => _codes[map]).Distinct().OrderBy(code => code, StringComparer.Ordinal).ToList();
            return codes.Count > 0 ? string.Join("/", codes) : null;
        }

        // Reads the server's location list when it's new.
        public static void Check()
        {
            if (!TarkovApplication.Exist(out var app)) return;
            var settings = app.Session?.LocationSettings;
            int count = settings?.locations == null ? 0 : settings.locations.Count;
            if (count == 0 || _source != null && _source.Pointer == settings.Pointer && _count == count) return;

            var codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var entry = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var location in settings.locations.Values)
            {
                string id = location?.Id;
                if (string.IsNullOrEmpty(id) || location.IsHideout) continue;
                codes[id] = Code(Shown(location));
                if (location.Enabled && !location.Locked) open.Add(id);
                var access = location.access;
                if (access == null) continue;
                foreach (var list in new[] { access.menu_PVE, access.menu_PVP, access.transit_PVE, access.transit_PVP })
                {
                    if (list == null || list.Count == 0) continue;
                    foreach (string item in list.Keys)
                        if (!string.IsNullOrEmpty(item)) Add(entry, item, id);
                }
            }
            _source = settings;
            _count = count;
            string shown = string.Join(", ", codes.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value + (open.Contains(p.Key) ? "" : " (closed)")))
                           + "; asked for at the door: " + string.Join(", ", entry.Select(p => p.Key + "=" + string.Join("/", p.Value)));
            if (shown == _shown) return;
            _shown = shown;
            _open = open;
            _entry = entry;
            _codes = codes;
            Version++;
            Plugin.Log.LogInfo("Map codes: " + shown);
        }

        // localized name (Ground Zero, not Sandbox)
        private static string Shown(LocationSettings.Location location)
        {
            var locales = LocalizationManager.Instance;
            if (locales != null && !string.IsNullOrEmpty(location._Id)
                && locales.TryGetLocalization(location._Id + " Name", locales.Culture, out string shown) && !string.IsNullOrEmpty(shown))
                return shown;
            return string.IsNullOrEmpty(location.Name) ? location.Id : location.Name;
        }

        // Woods WDS, Customs CST, Ground Zero GZR, Streets of Tarkov STR, The Lab LAB.
        public static string Code(string name)
        {
            var words = name.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant())
                .Where(w => w.Length > 0).ToList();
            var main = words.Where(w => w != "THE" && w != "OF").ToList();
            if (main.Count == 0) main = words;
            if (main.Count == 0) return name;

            string last = main[main.Count - 1];
            var code = new StringBuilder();
            foreach (string word in main)
                if (code.Length < 3) code.Append(word[0]);
            foreach (char c in last.Skip(1))
                if (code.Length < 3 && LetterVowels.IndexOf(c) < 0) code.Append(c);
            if (code.Length < 3 && main.Count == 1) return last.Length > 3 ? last.Substring(0, 3) : last;
            return code.ToString();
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
                File.WriteAllText(Path.Combine(Shipped.Folder, LearnedFile), JsonSerializer.Serialize(saved, Indented));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Couldn't save {LearnedFile}: {e}");
            }
        }
    }
}
