using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EFT;
using EFT.Interactive;
using HarmonyLib;
using JsonType;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace StatIndex
{
    // SPT 4.1: maps come in versions (backports, see Variants.Spt41.cs), so a raid scan is kept per map version.
    // Which list counts for a map, checked on every boot:
    // 1. scans of installed backports (from a map version picker), so the backport wins while it's installed
    // 2. else the vanilla scan
    // 3. else the shipped list
    // A backport's scan is kept when it's uninstalled, and counts again if it comes back.
    internal static partial class KeyMaps
    {
        // a key on this many vehicle models is the models' default, not a real lock
        private const int VehicleModels = 3;

        // map id -> map version -> key ids, from raids
        private static Dictionary<string, Dictionary<string, HashSet<string>>> _learned =
            new Dictionary<string, Dictionary<string, HashSet<string>>>(StringComparer.OrdinalIgnoreCase);

        public static void Load()
        {
            try
            {
                string learned = Path.Combine(Shipped.Folder, LearnedFile);
                if (File.Exists(learned))
                {
                    var read = new Dictionary<string, Dictionary<string, HashSet<string>>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var map in JObject.Parse(File.ReadAllText(learned)).Properties())
                    {
                        var versions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                        // older files: one list per map, counted as vanilla
                        if (map.Value is JArray list)
                            versions[Variants.Original] = Ids(list.Values<string>());
                        else if (map.Value is JObject byVersion)
                            foreach (var version in byVersion.Properties())
                                if (version.Value is JArray ids) versions[version.Name] = Ids(ids.Values<string>());
                        if (versions.Count > 0) read[map.Name] = versions;
                    }
                    _learned = read;
                }
                Plugin.Log.LogInfo($"Key maps: {_learned.Count} maps learned in raids");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Couldn't read {LearnedFile}: {e}");
            }
        }

        // Picks each map's list (see the top of the class).
        private static void Rebuild()
        {
            var active = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in Shipped.Maps)
                foreach (var map in pair.Value)
                {
                    if (!active.TryGetValue(map, out var keys)) active[map] = keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    keys.Add(pair.Key);
                }
            var picked = new List<string>();
            foreach (var map in _learned)
            {
                var lists = map.Value.Where(v => !Variants.IsOriginal(v.Key) && Variants.Installed(map.Key, v.Key)).ToList();
                if (lists.Count == 0) lists = map.Value.Where(v => Variants.IsOriginal(v.Key)).ToList();
                // only scans of uninstalled backports: the shipped list stays
                if (lists.Count == 0) continue;
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var list in lists) keys.UnionWith(list.Value);
                active[map.Key] = keys;
                picked.Add(map.Key + "=" + string.Join("+", lists.Select(v => v.Key)));
            }
            var maps = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var map in active)
                foreach (string key in map.Value) Add(maps, key, map.Key);
            _maps = maps;
            Version++;
            Plugin.Log.LogInfo("Key maps from raids: " + (picked.Count > 0 ? string.Join(", ", picked) : "none"));
        }

        // every plugin has loaded by now, so the picker knows which backports are installed
        static partial void LocationsRead() => Rebuild();

        private static bool IsOpen(LocationSettings.Location location) => location.Enabled || _learned.ContainsKey(location.Id);

        private static IEnumerable<string> AskedFor(LocationSettings.Location location) => location.AccessKeys ?? new string[0];

        private static bool VehicleDefault(string key, HashSet<string> models) =>
            Shipped.VehicleDefaults.Contains(key) || models.Count >= VehicleModels;

        // Kamaz_4310_on (1) -> kamaz_4310
        private static readonly System.Text.RegularExpressions.Regex ModelState = new System.Text.RegularExpressions.Regex(
            @"(\s*\(\d+\))+$|_(on|off|open|closed)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static string Model(string name)
        {
            string previous = null;
            while (previous != name)
            {
                previous = name;
                name = ModelState.Replace(name, "");
            }
            return name.ToLowerInvariant();
        }

        public static void Learn(GameWorld world)
        {
            string map = world?.LocationId;
            if (string.IsNullOrEmpty(map)) return;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var models = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var onDoors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // inactive too: the scan replaces the map's list, so a lock off at raid start must still count
            foreach (var thing in UnityEngine.Object.FindObjectsOfType<WorldInteractiveObject>(true))
            {
                if (string.IsNullOrEmpty(thing.KeyId)) continue;
                if (thing is Trunk)
                {
                    if (!models.TryGetValue(thing.KeyId, out var set)) models[thing.KeyId] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    set.Add(Model(thing.transform.parent != null ? thing.transform.parent.name : ""));
                }
                else onDoors.Add(thing.KeyId);
            }
            foreach (var pair in models)
                if (!VehicleDefault(pair.Key, pair.Value)) keys.Add(pair.Key);
            keys.UnionWith(onDoors);
            if (keys.Count == 0) return;

            string version = Variants.Current(map);
            if (version == null)
            {
                Plugin.Log.LogWarning($"Found {keys.Count} locks on {map}, not saved: the map version picker hasn't said which version of the map loaded");
                return;
            }

            var onMap = Shipped.Maps.Where(p => p.Value.Contains(map, StringComparer.OrdinalIgnoreCase)).Select(p => p.Key).ToList();
            if (!_learned.TryGetValue(map, out var versions))
                _learned[map] = versions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            versions.TryGetValue(version, out var known);
            int added = known == null ? keys.Count : keys.Count(k => !known.Contains(k));
            int removed = known == null ? 0 : known.Count(k => !keys.Contains(k));
            // this scan is now this map version's whole list
            versions[version] = keys;
            Plugin.Log.LogInfo($"Found {keys.Count} locks on {map} ({version}): {added} new, {removed} gone since last raid, "
                               + $"{onMap.Count(k => !keys.Contains(k))} of the {onMap.Count} shipped for it not seen");
            if (added == 0 && removed == 0) return;

            Rebuild();
            try
            {
                var save = _learned.ToDictionary(p => p.Key, p => p.Value.ToDictionary(v => v.Key,
                    v => v.Value.OrderBy(k => k, StringComparer.Ordinal).ToArray()));
                File.WriteAllText(Path.Combine(Shipped.Folder, LearnedFile), Interop.WriteJson(save));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Couldn't save {LearnedFile}: {e}");
            }
        }
    }

    [HarmonyPatch(typeof(GameWorld), nameof(GameWorld.OnGameStarted))]
    internal static class GameStartedPatch
    {
        [HarmonyPostfix]
        private static void Postfix(GameWorld __instance)
        {
            try
            {
                KeyMaps.Learn(__instance);
            }
            catch (Exception e)
            {
                Errors.Log(e);
            }
        }
    }
}
