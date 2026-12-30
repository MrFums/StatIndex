using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using EFT;
using JsonType;

namespace StatIndex
{
    // Which map a key is for. Locks live in the map scenes, which the server knows nothing about, so:
    // - statindex-data.json: every map's locks, read from the game files by tools/build_data.py
    // - learned-locks.json: locks found in raids. How the two go together: KeyMaps.Spt5.cs and KeyMaps.Spt41.cs
    // Map names, open maps and the items a map asks for at the door come from the server's location list.
    internal static partial class KeyMaps
    {
        private const string LearnedFile = "learned-locks.json";
        private const string CaseWord = "CASE";
        private const string QuestWord = "QUEST";
        private const string NoUseWord = "NO USE";
        private const string LetterVowels = "AEIOUY";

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

        private static HashSet<string> Ids(IEnumerable<string> ids) =>
            new HashSet<string>((ids ?? Array.Empty<string>()).Where(id => !string.IsNullOrEmpty(id)), StringComparer.OrdinalIgnoreCase);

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

        static partial void LocationsRead();

        // Reads the server's location list when it's new.
        public static void Check()
        {
            if (!TarkovApplication.Exist(out var app)) return;
            var settings = app.Session?.LocationSettings;
            int count = settings?.locations == null ? 0 : settings.locations.Count;
            if (count == 0 || _source != null && Interop.Same(_source, settings) && _count == count) return;

            var codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var entry = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var location in settings.locations.Values)
            {
                string id = location?.Id;
                if (string.IsNullOrEmpty(id) || location.IsHideout) continue;
                codes[id] = Code(Shown(location));
                if (IsOpen(location)) open.Add(id);
                foreach (string item in AskedFor(location))
                    if (!string.IsNullOrEmpty(item)) Add(entry, item, id);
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
            LocationsRead();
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
    }
}
