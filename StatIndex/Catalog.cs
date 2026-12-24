using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime;
using JsonType;

namespace StatIndex
{
    // What the stats need from one of the server's item templates.
    internal sealed class ItemStats
    {
        public string Id;
        public bool IsAmmo, IsKey, IsMod;
        public int Penetration, Damage, Projectiles;
        public float Ergonomics, Recoil;
        // its own class, and the best class counting its built-in inserts
        public int ArmorClass, BuiltInClass;
        public bool TakesPlates;
        // can have armor in its slots (not weapons or attachments)
        public bool HoldsArmor;
        // grid cells inside, 0 for what isn't carried
        public int Cells;
        public bool IsSecure;
        // a pack of one kind of round, with that round's numbers above
        public bool IsPack;
        public bool IsMagazine;
        // 1-8x, 1/4x; null without magnification
        public string Zoom;
        public Cures Cures;
        public float Energy, Water;
        // null for what isn't a grenade
        public string GrenadeKind;
        public bool OnImpact;
        public float Fuse;
        public int Fragments, Seconds;
    }

    [Flags]
    internal enum Cures
    {
        None = 0,
        LightBleed = 1,
        HeavyBleed = 2,
        Fracture = 4,
        // a blacked limb, by surgery
        Limb = 8,
        Pain = 16,
        Toxin = 32
    }

    // Every item template, read once. Read again only when the game loads another set.
    internal static class Catalog
    {
        [Flags]
        private enum Shape
        {
            None = 0,
            Ammo = 1,
            Mod = 2,
            Key = 4,
            Compound = 8,
            Armored = 16,
            Vest = 32,
            Lockable = 64,
            // containers that aren't carried
            Fixed = 128,
            Secure = 256,
            Weapon = 512,
            Pack = 1024,
            Magazine = 2048,
            Sight = 4096,
            Meds = 8192,
            Food = 16384,
            Grenade = 32768
        }

        // keeps the set alive, so its pointer can't be reused
        private static ItemTemplates _source;
        private static int _count;
        private static readonly Dictionary<IntPtr, Shape> Shapes = new Dictionary<IntPtr, Shape>();

        public static Dictionary<IntPtr, ItemStats> ByTemplate { get; private set; } = new Dictionary<IntPtr, ItemStats>();
        public static Dictionary<string, ItemStats> ById { get; private set; } = new Dictionary<string, ItemStats>();
        // keys that open an item (the pistol case)
        public static HashSet<string> CaseKeys { get; private set; } = new HashSet<string>();
        public static int Version { get; private set; }

        // False until the game has its item templates.
        public static bool Check()
        {
            if (!Singleton<ItemFactory>.Instantiated) return false;
            var templates = Singleton<ItemFactory>.Instance?.ItemTemplates;
            int count = templates == null ? 0 : templates.Count;
            if (count == 0) return false;
            if (_source != null && _source.Pointer == templates.Pointer && _count == count) return true;
            Read(templates);
            _source = templates;
            _count = count;
            Version++;
            return true;
        }

        private static void Read(ItemTemplates templates)
        {
            var byTemplate = new Dictionary<IntPtr, ItemStats>();
            var byId = new Dictionary<string, ItemStats>(StringComparer.OrdinalIgnoreCase);
            var caseKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var inserts = new List<(ItemStats Item, string Insert)>();
            var packs = new List<(ItemStats Item, string Round)>();
            foreach (var template in templates.Values)
            {
                if (template == null) continue;
                var item = new ItemStats { Id = template.StringId };
                if (string.IsNullOrEmpty(item.Id)) continue;
                byTemplate[template.Pointer] = item;
                byId[item.Id] = item;

                var shape = ShapeOf(template);
                item.IsAmmo = (shape & Shape.Ammo) != 0;
                item.IsMod = (shape & Shape.Mod) != 0;
                item.IsKey = (shape & Shape.Key) != 0;
                item.IsSecure = (shape & Shape.Secure) != 0;
                if (item.IsAmmo)
                {
                    var ammo = template.Cast<AmmoTemplate>();
                    item.Penetration = ammo.PenetrationPower;
                    item.Damage = ammo.Damage;
                    item.Projectiles = ammo.ProjectileCount;
                }
                item.IsMagazine = (shape & Shape.Magazine) != 0;
                if ((shape & Shape.Pack) != 0)
                {
                    string round = OnlyRound(template.Cast<AmmoBoxTemplate>());
                    if (round != null) packs.Add((item, round));
                }
                if ((shape & Shape.Sight) != 0) item.Zoom = ZoomOf(template.Cast<SightModTemplate>());
                if ((shape & Shape.Meds) != 0) item.Cures = CuresOf(template.Cast<MedsTemplate>().DamageEffects);
                if ((shape & Shape.Food) != 0)
                {
                    var effects = template.Cast<FoodDrinkTemplate>().HealthEffects;
                    item.Energy = Effect(effects, EHealthFactorType.Energy);
                    item.Water = Effect(effects, EHealthFactorType.Hydration);
                }
                if ((shape & Shape.Grenade) != 0) ReadGrenade(item, template.Cast<ThrowWeapTemplate>());
                if (item.IsMod)
                {
                    var mod = template.Cast<ModTemplate>();
                    item.Ergonomics = mod.Ergonomics;
                    item.Recoil = mod.Recoil;
                }
                if ((shape & Shape.Armored) != 0) item.ArmorClass = template.Cast<ArmoredEquipmentTemplate>().armorClass;
                else if ((shape & Shape.Vest) != 0) item.ArmorClass = template.Cast<VestTemplate>().armorClass;
                item.BuiltInClass = item.ArmorClass;
                if ((shape & Shape.Lockable) != 0)
                    foreach (string id in template.Cast<LockableContainerTemplate>().KeyIds ?? Array.Empty<string>())
                        if (!string.IsNullOrEmpty(id)) caseKeys.Add(id);

                if ((shape & Shape.Compound) == 0) continue;
                var compound = template.Cast<CompoundItemTemplate>();
                if (compound.Grids != null && (shape & Shape.Fixed) == 0)
                    foreach (var grid in compound.Grids)
                        if (grid != null) item.Cells += grid.GridWidth * grid.GridHeight;
                if ((shape & (Shape.Mod | Shape.Weapon)) != 0 || compound.Slots == null || compound.Slots.Length == 0) continue;
                item.HoldsArmor = true;
                foreach (var slot in compound.Slots)
                {
                    if (slot == null || !Stats.IsArmorSlot(slot)) continue;
                    if (!slot.Locked)
                    {
                        item.TakesPlates = true;
                        continue;
                    }
                    foreach (var filter in slot.Filters)
                        if (filter?.Filter != null)
                            foreach (var id in filter.Filter)
                                if (id != null) inserts.Add((item, id.ToString()));
                }
            }
            foreach (var (item, insert) in inserts)
                if (byId.TryGetValue(insert, out var built)) item.BuiltInClass = Math.Max(item.BuiltInClass, built.ArmorClass);
            foreach (var (item, round) in packs)
            {
                if (!byId.TryGetValue(round, out var inside) || !inside.IsAmmo) continue;
                item.IsPack = true;
                item.Penetration = inside.Penetration;
                item.Damage = inside.Damage;
                item.Projectiles = inside.Projectiles;
            }
            ByTemplate = byTemplate;
            ById = byId;
            CaseKeys = caseKeys;
        }

        private static string OnlyRound(AmmoBoxTemplate pack)
        {
            string round = null;
            if (pack.StackSlots == null) return null;
            foreach (var slot in pack.StackSlots)
            {
                if (slot?.Filters == null) continue;
                foreach (var filter in slot.Filters)
                {
                    if (filter?.Filter == null) continue;
                    foreach (var id in filter.Filter)
                    {
                        if (id == null) continue;
                        if (round != null && round != id.ToString()) return null;
                        round = id.ToString();
                    }
                }
            }
            return round;
        }

        // The sight with the most magnification: a scope can have a 1x dot on top.
        private static string ZoomOf(SightModTemplate sight)
        {
            if (sight.Zooms == null) return null;
            var best = new List<float>();
            foreach (var zooms in sight.Zooms)
            {
                if (zooms == null || zooms.Length == 0) continue;
                var steps = zooms.Where(zoom => zoom > 0f).Distinct().OrderBy(zoom => zoom).ToList();
                if (steps.Count > 0 && (best.Count == 0 || steps[steps.Count - 1] > best[best.Count - 1])) best = steps;
            }
            // some scopes have 1 here whatever their glass does, so 1x isn't worth showing
            if (best.Count == 0 || best[best.Count - 1] <= 1f) return null;
            return string.Join(sight.IsAdjustableOptic ? "-" : "/", best.Select(zoom => zoom.ToString("0.##", CultureInfo.InvariantCulture))) + "x";
        }

        private static Cures CuresOf(Il2CppSystem.Collections.Generic.Dictionary<EDamageEffectType, DamageEffectSpecification> effects)
        {
            var cures = Cures.None;
            if (effects == null) return cures;
            if (effects.ContainsKey(EDamageEffectType.LightBleeding)) cures |= Cures.LightBleed;
            if (effects.ContainsKey(EDamageEffectType.HeavyBleeding)) cures |= Cures.HeavyBleed;
            if (effects.ContainsKey(EDamageEffectType.Fracture)) cures |= Cures.Fracture;
            if (effects.ContainsKey(EDamageEffectType.DestroyedPart)) cures |= Cures.Limb;
            if (effects.ContainsKey(EDamageEffectType.Pain)) cures |= Cures.Pain;
            if (effects.ContainsKey(EDamageEffectType.Intoxication)) cures |= Cures.Toxin;
            return cures;
        }

        private static float Effect(Il2CppSystem.Collections.Generic.Dictionary<EHealthFactorType, HealthEffectSpecification> effects, EHealthFactorType type) =>
            effects != null && effects.ContainsKey(type) ? effects[type].Value : 0f;

        private static void ReadGrenade(ItemStats item, ThrowWeapTemplate grenade)
        {
            // frag_grenade -> frag
            item.GrenadeKind = grenade.ThrowType.ToString().Split('_')[0];
            item.OnImpact = grenade.MinTimeToContactExplode > 0f;
            item.Fuse = grenade.ExplDelay;
            item.Fragments = grenade.FragmentsCount;
            item.Seconds = grenade.EmitTime;
        }

        private static Shape ShapeOf(ItemTemplate template)
        {
            IntPtr type = IL2CPP.il2cpp_object_get_class(template.Pointer);
            if (Shapes.TryGetValue(type, out var shape)) return shape;
            if (template.TryCast<AmmoTemplate>() != null) shape |= Shape.Ammo;
            if (template.TryCast<ModTemplate>() != null) shape |= Shape.Mod;
            if (template.TryCast<KeyTemplate>() != null) shape |= Shape.Key;
            if (template.TryCast<CompoundItemTemplate>() != null) shape |= Shape.Compound;
            if (template.TryCast<ArmoredEquipmentTemplate>() != null) shape |= Shape.Armored;
            if (template.TryCast<VestTemplate>() != null) shape |= Shape.Vest;
            if (template.TryCast<LockableContainerTemplate>() != null) shape |= Shape.Lockable;
            if (template.TryCast<MobContainerTemplate>() != null) shape |= Shape.Secure;
            if (template.TryCast<WeaponTemplate>() != null) shape |= Shape.Weapon;
            if (template.TryCast<AmmoBoxTemplate>() != null) shape |= Shape.Pack;
            if (template.TryCast<MagazineTemplate>() != null) shape |= Shape.Magazine;
            if (template.TryCast<SightModTemplate>() != null) shape |= Shape.Sight;
            if (template.TryCast<MedsTemplate>() != null) shape |= Shape.Meds;
            if (template.TryCast<FoodDrinkTemplate>() != null) shape |= Shape.Food;
            if (template.TryCast<ThrowWeapTemplate>() != null) shape |= Shape.Grenade;
            if (template.TryCast<LootContainerTemplate>() != null || template.TryCast<StashTemplate>() != null
                || template.TryCast<PocketsTemplate>() != null || template.TryCast<StationaryContainerTemplate>() != null
                || template.TryCast<HideoutAreaContainerTemplate>() != null) shape |= Shape.Fixed;
            Shapes[type] = shape;
            return shape;
        }
    }
}
