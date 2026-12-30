using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace StatIndex
{
    // Read by the F12 Configuration Manager by name.
    internal sealed class ConfigurationManagerAttributes
    {
        public Action<ConfigEntryBase> CustomDrawer;
    }

    // Ammo style for F12: one button per style, written as it shows on the item.
    internal static class AmmoStyleField
    {
        private static readonly (AmmoStyle Style, string Label)[] Shown =
        {
            (AmmoStyle.Colons, "[P:53 D:42]"),
            (AmmoStyle.Letters, "[P53 D42]"),
            (AmmoStyle.Slash, "[53/42]")
        };

        public static void Draw(ConfigEntryBase entryBase)
        {
            var entry = (ConfigEntry<AmmoStyle>)entryBase;
            GUILayout.BeginHorizontal();
            foreach (var shown in Shown)
            {
                bool on = GUILayout.Toggle(entry.Value == shown.Style, shown.Label, GUI.skin.button);
                if (on && entry.Value != shown.Style) entry.Value = shown.Style;
            }
            GUILayout.EndHorizontal();
        }
    }

    // Colour picker for F12: swatch, hex field, and RGB sliders when the swatch is clicked.
    internal static class ColourField
    {
        private static readonly Dictionary<ConfigEntryBase, string> Typed = new Dictionary<ConfigEntryBase, string>();
        private static readonly HashSet<ConfigEntryBase> Open = new HashSet<ConfigEntryBase>();
        private static GUIStyle _swatch;

        private static GUIStyle Swatch
        {
            get
            {
                if (_swatch == null)
                {
                    _swatch = new GUIStyle();
                    _swatch.normal.background = Texture2D.whiteTexture;
                    _swatch.hover.background = Texture2D.whiteTexture;
                    _swatch.active.background = Texture2D.whiteTexture;
                    _swatch.margin = new RectOffset(4, 4, 3, 3);
                }

                return _swatch;
            }
        }

        public static void Draw(ConfigEntryBase entryBase)
        {
            var entry = (ConfigEntry<string>)entryBase;
            if (!Hex.TryParse(entry.Value, out byte r, out byte g, out byte b))
                Hex.TryParse((string)entry.DefaultValue, out r, out g, out b);
            string current = Hex.Of(r, g, b);

            GUILayout.BeginVertical();
            GUILayout.BeginHorizontal();

            Color previous = GUI.backgroundColor;
            GUI.backgroundColor = Interop.Rgb(r, g, b);
            if (GUILayout.Button(GUIContent.none, Swatch, GUILayout.Width(70), GUILayout.Height(18)) && !Open.Remove(entry))
                Open.Add(entry);
            GUI.backgroundColor = previous;

            // what's typed stays as typed until the colour changes another way
            if (Typed.TryGetValue(entry, out string typing) && Hex.TryParse(typing, out byte tr, out byte tg, out byte tb)
                && Hex.Of(tr, tg, tb) != current)
            {
                Typed.Remove(entry);
                typing = null;
            }

            string shown = typing ?? current;
            string edited = GUILayout.TextField(shown, 9, GUILayout.Width(80));
            if (edited != shown)
            {
                Typed[entry] = edited;
                if (Hex.TryParse(edited, out tr, out tg, out tb))
                    entry.Value = Hex.Of(tr, tg, tb);
            }

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            if (Open.Contains(entry))
            {
                string picked = Hex.Of(Slider("R", r), Slider("G", g), Slider("B", b));
                if (picked != current)
                {
                    Typed.Remove(entry);
                    entry.Value = picked;
                }
            }

            GUILayout.EndVertical();
        }

        private static byte Slider(string name, byte value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(name, GUILayout.Width(16));
            float result = GUILayout.HorizontalSlider(value / 255f, 0f, 1f, GUILayout.ExpandWidth(true));
            byte picked = (byte)Math.Round(Math.Min(Math.Max(result, 0f), 1f) * 255f);
            GUILayout.Label(picked.ToString(), GUILayout.Width(30));
            GUILayout.EndHorizontal();
            return picked;
        }
    }
}
