global using Ref = System.Object;
global using GameLists = System.Collections.Generic;
global using Vector3s = UnityEngine.Vector3[];

using System.Collections.Generic;
using EFT;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using Newtonsoft.Json;

namespace StatIndex
{
    // SPT 4.1: game objects are plain .NET ones. The same calls as Interop.Spt5.cs, so the rest is written once.
    internal static partial class Interop
    {
        // protected here
        private static readonly AccessTools.FieldRef<ItemView, ItemController> Owner =
            AccessTools.FieldRefAccess<ItemView, ItemController>("ItemController");

        public static Ref Key(object obj) => obj;

        public static bool Same(object a, object b) => ReferenceEquals(a, b);

        public static Ref TypeOf(object obj) => obj.GetType();

        public static T TryCast<T>(this object obj) where T : class => obj as T;

        public static T Cast<T>(this object obj) where T : class => (T)obj;

        public static bool Alive(UnityEngine.Object obj) => obj != null;

        public static Vector3s Vectors(int count) => new UnityEngine.Vector3[count];

        public static IEnumerable<T> Items<T>(IEnumerable<T> source) => source ?? new T[0];

        // a struct here: comparing one with null compiles, then throws
        public static string IdText(MongoID id)
        {
            string text = id.ToString();
            return text.Length > 0 ? text : null;
        }

        public static ItemController OwnerOf(ItemView cell) => Owner(cell);

        public static T ReadJson<T>(string text) => JsonConvert.DeserializeObject<T>(text);

        public static string WriteJson(object value) => JsonConvert.SerializeObject(value, Formatting.Indented);
    }
}
