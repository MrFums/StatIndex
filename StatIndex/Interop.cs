using System.Globalization;
using UnityEngine;

namespace StatIndex
{
    // What the game versions do differently: Interop.Spt5.cs and Interop.Spt41.cs.
    internal static partial class Interop
    {
        public static Vector2 V2(float x, float y)
        {
            Vector2 v = default;
            v.x = x;
            v.y = y;
            return v;
        }

        public static Color Rgb(byte r, byte g, byte b)
        {
            Color colour = default;
            colour.r = r / 255f;
            colour.g = g / 255f;
            colour.b = b / 255f;
            colour.a = 1f;
            return colour;
        }
    }

    internal static class Hex
    {
        public static bool TryParse(string text, out byte r, out byte g, out byte b)
        {
            r = g = b = 0;
            string hex = (text ?? string.Empty).Trim().TrimStart('#');
            // the 4.1 config wrote the alpha too
            if (hex.Length == 8) hex = hex.Substring(0, 6);
            if (hex.Length != 6 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value)) return false;
            r = (byte)(value >> 16);
            g = (byte)(value >> 8);
            b = (byte)value;
            return true;
        }

        public static string Of(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";
    }
}
