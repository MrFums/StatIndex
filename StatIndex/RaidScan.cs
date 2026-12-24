using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace StatIndex
{
    // Reads a raid's locks once, while the deploy screen is up.
    internal static class RaidScan
    {
        // a key on this many vehicle models is the models' default, not a real lock
        private const int VehicleModels = 3;
        // Kamaz_4310_on (1) -> kamaz_4310
        private static readonly Regex ModelState = new Regex(@"(\s*\(\d+\))+$|_(on|off|open|closed)$", RegexOptions.IgnoreCase);

        private static GameWorld _done;

        public static void Tick()
        {
            if (!Singleton<GameWorld>.Instantiated)
            {
                _done = null;
                return;
            }
            var world = Singleton<GameWorld>.Instance;
            if (world == null || _done is not null && _done.Pointer == world.Pointer) return;
            // the hideout isn't in the map list
            string map = world.LocationId;
            if (!KeyMaps.Knows(map) || world.MainPlayer == null) return;
            _done = world;
            Scan(map);
        }

        internal static void Scan(string map)
        {
            var locked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var spare = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var vehicles = new Dictionary<string, (HashSet<string> Models, bool Locked)>(StringComparer.OrdinalIgnoreCase);
            // inactive too: a lock that's off at raid start can still turn on
            foreach (var found in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<WorldInteractiveObject>(),
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var thing = found?.TryCast<WorldInteractiveObject>();
                if (thing == null) continue;
                var reader = thing.TryCast<CardReader>();
                if (reader?._keyMap != null)
                    foreach (var card in reader._keyMap)
                        if (!string.IsNullOrEmpty(card?.KeyId)) (card.Success ? locked : spare).Add(card.KeyId);

                string key = thing.KeyId;
                bool needsKey = thing.InitialDoorState == EDoorState.Locked || thing.DoorState == EDoorState.Locked;
                var more = thing.TryCast<KeycardDoor>()?._additionalKeys;
                if (more != null)
                    foreach (string other in more)
                        if (!string.IsNullOrEmpty(other)) (needsKey ? locked : spare).Add(other);
                if (string.IsNullOrEmpty(key)) continue;
                if (thing.TryCast<Trunk>() == null)
                {
                    (needsKey ? locked : spare).Add(key);
                    continue;
                }
                if (!vehicles.TryGetValue(key, out var seen)) seen = (new HashSet<string>(), false);
                var parent = thing.transform.parent;
                seen.Models.Add(Model(parent != null ? parent.name : ""));
                vehicles[key] = (seen.Models, seen.Locked || needsKey);
            }
            foreach (var pair in vehicles)
                if (!Shipped.VehicleDefaults.Contains(pair.Key) && pair.Value.Models.Count < VehicleModels)
                    (pair.Value.Locked ? locked : spare).Add(pair.Key);
            if (locked.Count + spare.Count > 0) KeyMaps.Learn(map, locked, spare);
        }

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
    }
}
