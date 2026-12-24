using System;
using System.Collections.Generic;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StatIndex
{
    // Stats tab drawn under the item name in grid cells.
    internal static class CellLines
    {
        private const string LineName = "StatIndexLine";
        // a shown line is looked at every this many frames
        private const int Turns = 8;

        private enum Side
        {
            Own,
            Flea,
            Trader
        }

        // by the cell's pointer: the game keeps cells and reuses them
        private static readonly Dictionary<IntPtr, Line> Lines = new Dictionary<IntPtr, Line>();
        private static readonly List<Line> Order = new List<Line>();
        private static readonly List<Line> Settling = new List<Line>();
        private static readonly Dictionary<IntPtr, Side> Sides = new Dictionary<IntPtr, Side>();
        private static int _turn;

        public static void Update(GridItemView cell)
        {
            if (!Il2Cpp.Alive(cell) || !Il2Cpp.Alive(cell.Caption)) return;
            Lines.TryGetValue(cell.Pointer, out var line);
            if (line != null && !line.Alive) line = null;

            var item = cell.Item;
            string tight = null;
            string text = item == null || !Wanted(cell) ? null : Names.OnCell(item, cell.ItemController, out tight);
            if (string.IsNullOrEmpty(text))
            {
                line?.Show(null, null);
                return;
            }
            if (line == null) line = Create(cell);
            line.Show(text, tight);
            if (!line.Settling)
            {
                line.Settling = true;
                Settling.Add(line);
            }
        }

        public static void RefreshAll()
        {
            foreach (var line in Order.ToArray())
                if (line.Alive) Update(line.Cell);
        }

        public static void Tick()
        {
            for (int i = Settling.Count - 1; i >= 0; i--)
            {
                var line = Settling[i];
                if (line.Alive && line.Settle()) continue;
                line.Settling = false;
                Settling.RemoveAt(i);
            }

            _turn = (_turn + 1) % Turns;
            for (int i = Order.Count - 1 - _turn; i >= 0; i -= Turns)
            {
                var line = Order[i];
                if (line.Alive)
                {
                    line.Check();
                    continue;
                }
                if (Lines.TryGetValue(line.CellPointer, out var current) && current == line) Lines.Remove(line.CellPointer);
                Order[i] = Order[Order.Count - 1];
                Order.RemoveAt(Order.Count - 1);
            }
        }

        // The player's own side of the trade screen always shows.
        private static bool Wanted(GridItemView cell)
        {
            IntPtr type = IL2CPP.il2cpp_object_get_class(cell.Pointer);
            if (!Sides.TryGetValue(type, out var side))
            {
                side = cell.TryCast<RagfairOfferItemView>() != null ? Side.Flea
                    : cell.TryCast<TradingItemView>() != null && cell.TryCast<TradingPlayerItemView>() == null ? Side.Trader
                    : Side.Own;
                Sides[type] = side;
            }
            return side == Side.Own || (side == Side.Flea ? Plugin.LineOnFlea.Value : Plugin.LineOnTraders.Value);
        }

        private static Line Create(GridItemView cell)
        {
            TextMeshProUGUI caption = cell.Caption;
            var parent = cell.transform;
            // a cell the game copied brings a copy of our line with it
            for (var old = parent.Find(LineName); old != null; old = parent.Find(LineName))
                UnityEngine.Object.DestroyImmediate(old.gameObject);

            var tab = new GameObject(LineName);
            var rect = tab.AddComponent<RectTransform>();
            rect.SetParent(parent, false);
            var back = tab.AddComponent<Image>();
            back.raycastTarget = false;
            tab.AddComponent<LayoutElement>().ignoreLayout = true;

            TextMeshProUGUI label = UnityEngine.Object.Instantiate(caption, rect, false);
            label.name = "Text";
            foreach (var extra in label.GetComponents<Component>())
                if (extra.TryCast<RectTransform>() == null && extra.TryCast<TextMeshProUGUI>() == null && extra.TryCast<CanvasRenderer>() == null)
                    UnityEngine.Object.DestroyImmediate(extra);
            for (int i = label.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(label.transform.GetChild(i).gameObject);
            label.gameObject.SetActive(true);
            label.raycastTarget = false;
            label.enableWordWrapping = false;
            label.enableAutoSizing = false;
            label.overflowMode = TextOverflowModes.Overflow;
            label.richText = true;
            label.alignment = TextAlignmentOptions.Left;
            label.lineSpacing = LineSpacing;
            label.margin = Vector4.zero;
            var inside = label.rectTransform;
            inside.anchorMin = Il2Cpp.V2(0f, 0f);
            inside.anchorMax = Il2Cpp.V2(1f, 1f);
            inside.pivot = Il2Cpp.V2(0.5f, 0.5f);
            inside.offsetMin = inside.offsetMax = Il2Cpp.V2(0f, 0f);

            var line = new Line(cell, caption, rect, back, label);
            Lines[cell.Pointer] = line;
            Order.Add(line);
            return line;
        }

        private const float LineSpacing = -12f;
        // as a part of the text size
        private const float LineHeight = 1.06f, PadX = 0.35f, PadY = 0.125f;
        private const float Edge = 1f, RowGap = 1f;
        // the price row, as a part of the name's size: the same for roubles, dollars and barters
        private const float PriceRow = 1.82f;
        // cells lower than this are one row high
        private const float ShortCell = 8f;

        // A dark tab on the cell's edge, one stat a line. On the left it fills the corner item pictures leave empty.
        private sealed class Line
        {
            private const int SettleFrames = 10;
            private static readonly Il2CppStructArray<Vector3> Corners = new Il2CppStructArray<Vector3>(4);
            private static readonly Il2CppSystem.Collections.Generic.List<Graphic> Graphics = new Il2CppSystem.Collections.Generic.List<Graphic>();

            public readonly GridItemView Cell;
            public readonly IntPtr CellPointer;
            public bool Settling;
            private readonly TextMeshProUGUI _caption;
            private readonly RectTransform _tab;
            private readonly Image _back;
            private readonly TextMeshProUGUI _label;
            private readonly GameObject _object;
            private readonly float _nameSize;
            private readonly TradingItemView _trading;
            private string _text;
            private string _drawn;
            private string _tight;
            private bool _shown = true;
            private bool _onLeft;
            private int _settle;

            public Line(GridItemView cell, TextMeshProUGUI caption, RectTransform tab, Image back, TextMeshProUGUI label)
            {
                Cell = cell;
                CellPointer = cell.Pointer;
                _caption = caption;
                _tab = tab;
                _back = back;
                _label = label;
                _object = tab.gameObject;
                _nameSize = caption.fontSize;
                _trading = cell.TryCast<TradingItemView>();
            }

            public bool Alive => Il2Cpp.Alive(Cell) && Il2Cpp.Alive(_label) && Il2Cpp.Alive(_caption);

            public void Show(string text, string tight)
            {
                if (text == null)
                {
                    _text = null;
                    SetShown(false);
                    return;
                }
                _text = text;
                _tight = tight;
                _label.color = Plugin.LineColor;
                _back.color = Plugin.LineBack;
                _settle = SettleFrames;
                Place();
                SetShown(Visible());
                _tab.SetAsLastSibling();
            }

            private void SetShown(bool shown)
            {
                if (_shown == shown) return;
                _shown = shown;
                _object.SetActive(shown);
            }

            // The flea hides the name and traders fill the price a few frames late, so re-place for a bit.
            public bool Settle()
            {
                if (_text == null || !_shown || _settle-- <= 0) return false;
                if (Visible()) Place();
                else SetShown(false);
                return _shown;
            }

            public void Check()
            {
                if (!_shown) return;
                if (!Visible()) SetShown(false);
                else if (OnLeft() != _onLeft) Place();
            }

            private void Place()
            {
                _onLeft = OnLeft();
                var cellRect = Cell.transform.TryCast<RectTransform>();
                Rect cell = cellRect.rect;
                float width = cell.width, top = cell.y + cell.height;

                bool priced = _onLeft && Priced();
                string text = _text;
                float size, tab, from, down;
                while (true)
                {
                    if (text != _drawn) _label.text = _drawn = text;
                    size = _nameSize * Plugin.LineSize.Value / 100f;
                    float room = width - 2f * Edge - 2f * PadX * size;
                    _label.fontSize = size;
                    float wide = _label.GetPreferredValues(text).x;
                    // smaller rather than cut off in a one-cell item
                    if (wide > room)
                    {
                        size *= room / wide;
                        wide = room;
                        _label.fontSize = size;
                    }
                    tab = wide + 2f * PadX * size;
                    from = _onLeft ? cell.x : cell.x + width - Edge - tab;
                    down = Edge;
                    if (priced) down = PriceRow * _nameSize;
                    else
                    {
                        float row = RowBottom(cellRect, from, from + tab + Edge, top, cell.height / 2f);
                        if (row > 0f) down = row + RowGap;
                    }

                    // below the name or price a one-row cell has less room: an attachment's type icon is bottom-left
                    if (_tight == null || text == _tight || !_onLeft || down <= Edge || cell.height >= ShortCell * _nameSize) break;
                    text = _tight;
                }
                int lines = text.Split('\n').Length;

                float side = _onLeft ? 0f : 1f;
                _tab.anchorMin = _tab.anchorMax = _tab.pivot = Il2Cpp.V2(side, 1f);
                _tab.sizeDelta = Il2Cpp.V2(tab, (lines * LineHeight + 2f * PadY) * size);
                var inside = _label.rectTransform;
                inside.offsetMin = Il2Cpp.V2(PadX * size, 0f);
                _tab.anchoredPosition = Il2Cpp.V2(_onLeft ? Edge : -Edge, -down);
            }

            private bool Priced()
            {
                if (_trading == null) return false;
                var price = _trading._price;
                return price != null && price.gameObject.activeInHierarchy && !string.IsNullOrEmpty(price.text);
            }

            private bool OnLeft() => Plugin.LinePosition.Value == LinePlace.TopLeft || NameHidden();

            // How far down the cell's top row (name, price, container tag, quick-use number) reaches between xFrom and xTo.
            private float RowBottom(RectTransform cellRect, float xFrom, float xTo, float top, float half)
            {
                float taken = 0f;
                IntPtr tag = Il2Cpp.Key(Cell._tagColor);
                // the quick-use number, top left
                var bind = Cell._bindPanel;
                Transform badge = bind != null && bind.gameObject.activeInHierarchy ? bind.transform : null;
                Graphics.Clear();
                Cell.GetComponentsInChildren(Graphics);
                for (int i = 0; i < Graphics.Count; i++)
                {
                    var graphic = Graphics[i];
                    if (graphic == null || graphic.Pointer == _label.Pointer || !graphic.enabled || graphic.color.a <= 0f) continue;
                    Vector3 low, high;
                    var text = graphic.TryCast<TextMeshProUGUI>();
                    if (text != null)
                    {
                        // textBounds, since a text's own box often spans the whole cell
                        if (string.IsNullOrEmpty(text.text)) continue;
                        Bounds bounds = text.textBounds;
                        var rect = text.rectTransform;
                        low = cellRect.InverseTransformPoint(rect.TransformPoint(bounds.min));
                        high = cellRect.InverseTransformPoint(rect.TransformPoint(bounds.max));
                    }
                    else
                    {
                        if (graphic.Pointer != tag && (badge == null || !graphic.transform.IsChildOf(badge))) continue;
                        // 0 bottom-left, 2 top-right
                        graphic.rectTransform.GetWorldCorners(Corners);
                        low = cellRect.InverseTransformPoint(Corners[0]);
                        high = cellRect.InverseTransformPoint(Corners[2]);
                    }
                    if (Math.Max(low.y, high.y) < top - half) continue;
                    if (Math.Min(low.x, high.x) > xTo || Math.Max(low.x, high.x) < xFrom) continue;
                    taken = Math.Max(taken, top - Math.Min(low.y, high.y));
                }
                Graphics.Clear();
                return Math.Min(taken, half);
            }

            private bool Examining() => Cell.IsBeingExamined != null && Cell.IsBeingExamined.Value;

            private bool NameHidden() => !_caption.gameObject.activeSelf && !Examining();

            private bool Visible() => _text != null && Cell.Examined && Cell.IsSearched && !Examining();
        }
    }

    [HarmonyPatch(typeof(GridItemView), nameof(GridItemView.UpdateItemName))]
    internal static class UpdateItemNamePatch
    {
        [HarmonyPostfix]
        private static void Postfix(GridItemView __instance)
        {
            try
            {
                CellLines.Update(__instance);
            }
            catch (Exception e)
            {
                Errors.Log(e);
            }
        }
    }

    // cells are pooled and reused
    [HarmonyPatch(typeof(GridItemView), nameof(GridItemView.NewGridItemView))]
    internal static class NewGridItemViewPatch
    {
        [HarmonyPostfix]
        private static void Postfix(GridItemView __instance)
        {
            try
            {
                CellLines.Update(__instance);
            }
            catch (Exception e)
            {
                Errors.Log(e);
            }
        }
    }

    // the quick-use number comes and goes in the tab's corner
    [HarmonyPatch(typeof(GridItemView), nameof(GridItemView.SetItemBinding))]
    internal static class SetItemBindingPatch
    {
        [HarmonyPostfix]
        private static void Postfix(GridItemView __instance)
        {
            try
            {
                CellLines.Update(__instance);
            }
            catch (Exception e)
            {
                Errors.Log(e);
            }
        }
    }

    [HarmonyPatch(typeof(GridItemView), nameof(GridItemView.OnBeingExaminedChanged))]
    internal static class ExaminedPatch
    {
        [HarmonyPostfix]
        private static void Postfix(GridItemView __instance)
        {
            try
            {
                CellLines.Update(__instance);
            }
            catch (Exception e)
            {
                Errors.Log(e);
            }
        }
    }
}
