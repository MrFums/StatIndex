global using Ref = System.IntPtr;
global using GameLists = Il2CppSystem.Collections.Generic;
global using Vector3s = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<UnityEngine.Vector3>;

using System;
using System.Collections.Generic;
using System.Text.Json;
using EFT;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;

namespace StatIndex
{
    // SPT 5.0: game objects are IL2CPP's, so they're told apart by their pointer and cast with TryCast.
    internal static partial class Interop
    {
        private static readonly JsonSerializerOptions Indented = new JsonSerializerOptions { WriteIndented = true };

        public static Ref Key(Il2CppObjectBase obj) => obj == null ? IntPtr.Zero : obj.Pointer;

        public static bool Same(Il2CppObjectBase a, Il2CppObjectBase b) => Key(a) == Key(b);

        public static Ref TypeOf(Il2CppObjectBase obj) => IL2CPP.il2cpp_object_get_class(obj.Pointer);

        public static bool Alive(UnityEngine.Object obj) => obj is not null && obj.Pointer != IntPtr.Zero && obj;

        public static Vector3s Vectors(int count) => new Vector3s(count);

        public static IEnumerable<T> Items<T>(GameLists.IEnumerable<T> source) where T : Il2CppObjectBase
        {
            if (source == null) yield break;
            var enumerator = source.GetEnumerator();
            var plain = enumerator.Cast<Il2CppSystem.Collections.IEnumerator>();
            while (plain.MoveNext()) yield return enumerator.Current;
        }

        public static string IdText(MongoID id) => id?.ToString();

        public static ItemController OwnerOf(ItemView cell) => cell.ItemController;

        public static T ReadJson<T>(string text) => JsonSerializer.Deserialize<T>(text);

        public static string WriteJson(object value) => JsonSerializer.Serialize(value, Indented);
    }
}
