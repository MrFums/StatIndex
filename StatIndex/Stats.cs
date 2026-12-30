using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using EFT.InventoryLogic;

namespace StatIndex
{
    internal static class Stats
    {
        // Format from the Ammo style setting.
        public static string Ammo(ItemStats item)
        {
            if (!item.IsAmmo && !(item.IsPack && Plugin.AmmoPacks.Value) || item.Penetration == 0 && item.Damage == 0) return null;
            string damage = Damage(item);
            switch (Plugin.AmmoLook.Value)
            {
                case AmmoStyle.Letters: return $"[P{item.Penetration} D{damage}]";
                case AmmoStyle.Slash: return $"[{item.Penetration}/{damage}]";
                default: return $"[P:{item.Penetration} D:{damage}]";
            }
        }

        // Built-in class (own or locked inserts), + if it takes plates.
        public static string TemplateArmor(ItemStats item) =>
            item.BuiltInClass > 0 ? $"[Lv{item.BuiltInClass}{(item.TakesPlates ? "+" : "")}]" : null;

        // One class per plate slot (front, back, sides), - for empty; no plate slots = built-in class.
        // Armored add-ons (face shields) come first: Killa + C6 shield = 6/4.
        public static string ItemArmor(Item item, ItemStats stats)
        {
            int builtIn = stats.ArmorClass;
            var plates = new List<int>();
            var addOns = new List<int>();
            var slots = stats.HoldsArmor ? item.TryCast<CompoundItem>()?.Slots : null;
            if (slots != null)
            {
                foreach (var slot in slots)
                {
                    if (slot == null) continue;
                    if (!IsArmorSlot(slot))
                    {
                        AddOns(slot.ContainedItem, addOns);
                        continue;
                    }
                    int level = ClassOf(slot.ContainedItem);
                    if (slot.Locked) builtIn = Math.Max(builtIn, level);
                    else plates.Add(level);
                }
            }
            // front/back always shown; sides only up to the last fitted
            int keep = Math.Max(plates.FindLastIndex(level => level > 0) + 1, Math.Min(2, plates.Count));
            plates = plates.GetRange(0, keep);
            string shown = plates.Count > 0 ? string.Join("/", plates.Select(level => level > 0 ? level.ToString() : "-"))
                : builtIn > 0 ? builtIn.ToString() : null;
            var extra = addOns.Select(level => level.ToString()).Where(level => level != shown).Distinct().ToList();
            if (extra.Count > 0) shown = string.Join("/", shown != null ? extra.Append(shown) : extra);
            return shown != null ? $"[Lv{shown}]" : null;
        }

        private static void AddOns(Item child, List<int> found)
        {
            if (child == null) return;
            int level = ClassOf(child);
            if (level > 0)
            {
                found.Add(level);
                return;
            }
            var slots = child.TryCast<CompoundItem>()?.Slots;
            if (slots == null) return;
            foreach (var slot in slots)
                if (slot != null) AddOns(slot.ContainedItem, found);
        }

        private static int ClassOf(Item item)
        {
            var template = item?.Template;
            return template != null && Catalog.ByTemplate.TryGetValue(Interop.Key(template), out var stats) ? stats.ArmorClass : 0;
        }

        public static string Attachment(ItemStats item)
        {
            if (!item.IsMod) return null;
            string stats = Join(" ", item.Ergonomics != 0f ? "E" + Signed(item.Ergonomics) : null,
                item.Recoil != 0f ? "R" + Signed(item.Recoil) + "%" : null);
            return stats != null ? $"[{stats}]" : null;
        }

        private static string Signed(float value) => (value > 0f ? "+" : "") + value.ToString("0.#", CultureInfo.InvariantCulture);

        public static string Zoom(ItemStats item) => item.Zoom != null ? $"[{item.Zoom}]" : null;

        // What a med fixes, [LB/HB FRAC].
        public static string Meds(ItemStats item)
        {
            bool Has(Cures cure) => (item.Cures & cure) != 0;
            string fixes = Join(" ", Join("/", Has(Cures.LightBleed) ? "LB" : null, Has(Cures.HeavyBleed) ? "HB" : null),
                Has(Cures.Fracture) ? "FRAC" : null, Has(Cures.Limb) ? "LIMB" : null,
                Has(Cures.Pain) ? "PAIN" : null, Has(Cures.Toxin) ? "TOX" : null);
            return fixes != null ? $"[{fixes}]" : null;
        }

        public static string Food(ItemStats item)
        {
            string stats = Join(" ", item.Energy != 0f ? "EN" + Signed(item.Energy) : null, item.Water != 0f ? "HY" + Signed(item.Water) : null);
            return stats != null ? $"[{stats}]" : null;
        }

        // Fuse, then what it does: [3.5s 75 frags], [1s 90s smoke], [2s flash].
        public static string Grenade(ItemStats item, string between = " ")
        {
            if (item.GrenadeKind == null) return null;
            string does = item.GrenadeKind == "frag" ? item.Fragments > 0 ? item.Fragments + " frags" : null
                : item.Seconds > 0 ? item.Seconds + "s " + item.GrenadeKind : item.GrenadeKind;
            string fuse = item.OnImpact ? "impact" : item.Fuse > 0f ? item.Fuse.ToString("0.#", CultureInfo.InvariantCulture) + "s" : null;
            string text = Join(between, fuse, does);
            return text != null ? $"[{text}]" : null;
        }

        public static string Collector(ItemStats item) => QuestItems.Collector(item.Id) ? "[K]" : null;

        // Maps for keys, and for anything else a map asks for at the door (Icebreaker's repair kit).
        public static string Keys(ItemStats item)
        {
            string maps = item.IsKey ? KeyMaps.ForKey(item.Id) : KeyMaps.EntryTo(item.Id);
            return maps != null ? $"[{maps}]" : null;
        }

        public static string Cells(ItemStats item) => item.Cells > 0 ? $"[{item.Cells}]" : null;

        // each stat gets its own line in the cell
        public const string CellGap = "\n";
        private const string Faint = "<alpha=#8C>", Full = "<alpha=#FF>";
        // letters next to a number, and what sits between or after numbers
        private static readonly Regex Lesser = new Regex(@"[A-Za-z]+(?=[-+]?\d)|(?<=\d)[xs]|[/%]| (?:slots|frags|smoke|gas)$");

        // [P:20 D:54] as the cell's tab shows it: P 20 above D 54, numbers bright and the rest faint.
        public static string ForCell(string text, string unit = "")
        {
            if (text == null) return null;
            text = text.Trim('[', ']') + unit;
            return Lesser.Replace(text, part => Faint + part.Value + Full);
        }

        public static string AmmoForCell(ItemStats item)
        {
            string text = Ammo(item);
            if (text == null || Plugin.AmmoLook.Value == AmmoStyle.Slash) return ForCell(text);
            return $"{Faint}P{Full} {item.Penetration}{CellGap}{Faint}D{Full} {ForCell(Damage(item))}";
        }

        // The next round in a magazine, + when other kinds are loaded too. Nothing until the player has checked it.
        public static string Loaded(Item item, ItemController owner)
        {
            var magazine = item.TryCast<Magazine>();
            var next = magazine?.FirstRealAmmo()?.Template;
            if (next == null || !Catalog.ByTemplate.TryGetValue(Interop.Key(next), out var round)) return null;
            var inventory = owner?.TryCast<InventoryController>();
            if (inventory != null && !inventory.CheckedMagazine(magazine)) return null;
            string text = AmmoForCell(round);
            if (text == null) return null;
            var stacks = magazine.Cartridges?._items;
            if (stacks != null)
                foreach (var stack in stacks)
                    if (stack?.Template != null && !Interop.Same(stack.Template, next)) return text + Faint + "+" + Full;
            return text;
        }

        private static string Damage(ItemStats item) =>
            item.Projectiles > 1 ? item.Projectiles + "x" + item.Damage : item.Damage.ToString();

        public static string Join(string between, params string[] parts)
        {
            string text = string.Join(between, parts.Where(part => !string.IsNullOrEmpty(part)));
            return text.Length > 0 ? text : null;
        }

        public static bool IsArmorSlot(Slot slot)
        {
            var filters = slot.Filters;
            if (filters == null) return false;
            foreach (var filter in filters)
                if (filter != null && (filter.armorColliders?.Length > 0 || filter.armorPlateColliders?.Length > 0)) return true;
            return false;
        }
    }
}
