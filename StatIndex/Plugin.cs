using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace StatIndex
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "com.fums.statindex";
        public const string Name = "Fums-StatIndex";
        public const string Version = "1.1.0";
        private const string DefaultColour = "#D4C794";

        internal static new ManualLogSource Log;

        internal static Kind Ammo;
        internal static Kind Armor;
        internal static Kind Containers;
        internal static Kind Keys;
        internal static Kind Attachments;
        internal static Kind Collector;
        internal static Kind Scopes;
        internal static Kind Meds;
        internal static Kind Food;
        internal static Kind Grenades;

        internal static ConfigEntry<AmmoStyle> AmmoLook;
        internal static ConfigEntry<bool> AmmoPacks;
        internal static ConfigEntry<bool> LoadedMagazines;
        internal static ConfigEntry<LinePlace> LinePosition;
        internal static ConfigEntry<int> LineSize;
        internal static ConfigEntry<string> LineColour;
        internal static ConfigEntry<int> LineBackground;
        internal static ConfigEntry<bool> LineOnFlea;
        internal static ConfigEntry<bool> LineOnTraders;

        internal static Color LineColor { get; private set; }
        internal static Color LineBack { get; private set; }

        public override void Load()
        {
            Log = base.Log;
            // a Fika headless shows no items
            if (Application.isBatchMode)
            {
                Log.LogInfo("No screen (headless), nothing to do");
                return;
            }

            Ammo = new Kind(Config, "1. Ammo", "penetration and damage, [P:53 D:42]");
            AmmoLook = Config.Bind("1. Ammo", "Style", AmmoStyle.Colons,
                new ConfigDescription("How penetration and damage are written in names: [P:53 D:42], [P53 D42], or [53/42]. On the cell they're P 53 above D 42, or 53/42.", null,
                    new ConfigurationManagerAttributes { CustomDrawer = AmmoStyleField.Draw }));
            AmmoPacks = Config.Bind("1. Ammo", "Show on ammo packs", true,
                "Show the numbers of the rounds inside on ammo packs too, wherever rounds show theirs.");
            LoadedMagazines = Config.Bind("1. Ammo", "Show on loaded magazines", false,
                "Show the next round's numbers on the cell of a loaded magazine, with a + when other rounds are loaded too. In raid, only on magazines you've checked.");
            Armor = new Kind(Config, "2. Armor",
                "armor class, [Lv3+] (+ takes plates); on the cell each plate fitted, front first, - for an empty slot");
            Containers = new Kind(Config, "3. Containers", "grid cells inside, [35]");
            Keys = new Kind(Config, "4. Keys",
                "the map its lock is on, [CST]; [CASE] for an item's lock, [QUEST] when only a quest asks for it, [NO USE] for neither");
            Attachments = new Kind(Config, "5. Attachments", "ergonomics and recoil change, [E+2 R-2%]");
            Collector = new Kind(Config, "6. Collector", "[K] on items Fence's Collector quest (Kappa) asks for");

            const string line = "7. Cell line";
            LinePosition = Config.Bind(line, "Position", LinePlace.TopLeft,
                "Where the stats sit in the cell: on the left, or on the right under the item's name. "
                + "Traders and the flea hide names, so there they're always on the left.");
            LineSize = Config.Bind(line, "Text size %", 85,
                new ConfigDescription("Size of the stats line, as a percent of the item name's size.", new AcceptableValueRange<int>(30, 200)));
            LineColour = Config.Bind(line, "Colour", DefaultColour,
                new ConfigDescription("Colour of the stats line. Click the swatch for sliders, or type a hex code.", null,
                    new ConfigurationManagerAttributes { CustomDrawer = ColourField.Draw }));
            LineBackground = Config.Bind(line, "Background %", 70,
                new ConfigDescription("How dark the tab behind the stats is. 0 turns it off.", new AcceptableValueRange<int>(0, 100)));
            LineOnFlea = Config.Bind(line, "Show on flea offers", true,
                "Show the stats line on the flea market's offer pictures (the offer's name beside them has the stats too).");
            LineOnTraders = Config.Bind(line, "Show on trader stock", true,
                "Show the stats line on the items a trader sells. Your own items on the sell screen always show it.");

            Scopes = new Kind(Config, "8. Scopes", "magnification, [1-8x] when it zooms, [1/4x] when it switches");
            Meds = new Kind(Config, "9. Meds",
                "what it fixes: LB light bleed, HB heavy bleed, FRAC fracture, LIMB blacked limb, PAIN, TOX toxin");
            Food = new Kind(Config, "10. Food and drink", "energy and hydration for all of it, [EN+15 HY+65]");
            Grenades = new Kind(Config, "11. Grenades", "fuse and fragments, [3s 90 frags], or how long it smokes, [1s 90s smoke]");
            ReadColour();

            Shipped.Load();
            KeyMaps.Load();
            Config.SettingChanged += (_, e) =>
            {
                // line settings don't need the names rebuilt
                if (e?.ChangedSetting?.Definition.Section == line)
                {
                    ReadColour();
                    CellLines.RefreshAll();
                }
                else Names.Reset();
            };

            ClassInjector.RegisterTypeInIl2Cpp<Runner>();
            AddComponent<Runner>();
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            Log.LogInfo("StatIndex loaded");
        }

        private static void ReadColour()
        {
            if (!Hex.TryParse(LineColour.Value, out byte r, out byte g, out byte b))
            {
                Log.LogWarning($"\"{LineColour.Value}\" isn't a colour, using {DefaultColour}");
                Hex.TryParse(DefaultColour, out r, out g, out b);
            }
            LineColor = Il2Cpp.Rgb(r, g, b);
            Color back = Il2Cpp.Rgb(8, 9, 8);
            back.a = LineBackground.Value / 100f;
            LineBack = back;
        }
    }

    internal class Runner : MonoBehaviour
    {
        // seconds between checks for new game data once the names are ready
        private const float Every = 0.5f;
        private float _next;

        public Runner(IntPtr pointer) : base(pointer)
        {
        }

        private void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (Names.Ready && now < _next) return;
            _next = now + Every;
            Guard(Names.Tick);
            Guard(RaidScan.Tick);
        }

        private void LateUpdate() => Guard(CellLines.Tick);

        private static void Guard(Action work)
        {
            try
            {
                work();
            }
            catch (Exception e)
            {
                Errors.Log(e);
            }
        }
    }

    internal static class Errors
    {
        private const int Most = 20;
        private static int _count;

        public static void Log(Exception e)
        {
            if (++_count <= Most) Plugin.Log.LogError(e);
            if (_count == Most) Plugin.Log.LogError("Further errors aren't logged");
        }
    }

    internal enum AmmoStyle
    {
        // [P53 D42]
        Letters,
        // [P:53 D:42]
        Colons,
        // [53/42]
        Slash
    }

    internal enum LinePlace
    {
        UnderName,
        TopLeft
    }

    internal sealed class Kind
    {
        public readonly ConfigEntry<bool> OnName;
        public readonly ConfigEntry<bool> OnCell;

        public Kind(ConfigFile config, string section, string what)
        {
            OnName = config.Bind(section, "Show on full names", true,
                "Put it in front of the item's name (inspect window, trader and flea lists, tooltips): " + what + ".");
            OnCell = config.Bind(section, "Show on stash cell", true,
                "Show it on its own line in the item's cell: " + what + ".");
        }
    }
}
