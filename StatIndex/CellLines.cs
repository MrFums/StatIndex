using System;
using System.Collections.Generic;
using EFT.UI.DragAndDrop;
using HarmonyLib;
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

        // the game keeps cells and reuses them
        private static readonly Dictionary<Ref, Line> Lines = new Dictionary<Ref, Line>();
        private static readonly List<Line> Order = new List<Line>();
        private static readonly List<Line> Settling = new List<Line>();
        private static readonly Dictionary<Ref, Side> Sides = new Dictionary<Ref, Side>();
        private static int _turn;

        public static void Update(GridItemView cell)
        {
            if (!Interop.Alive(cell) || !Interop.Alive(cell.Caption)) return;
            Lines.TryGetValue(Interop.Key(cell), out var line);
            if (line != null && !line.Alive) line = null;

            var item = cell.Item;
            string tight = null;
            string text = item == null || !Wanted(cell) ? null : Names.OnCell(item, Interop.OwnerOf(cell), out tight);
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
                if (Lines.TryGetValue(line.CellKey, out var current) && current == line) Lines.Remove(line.CellKey);
                Order[i] = Order[Order.Count - 1];
                Order.RemoveAt(Order.Count - 1);
            }
        }

        // The player's own side of the trade screen always shows.
        private static bool Wanted(GridItemView cell)
        {
            Ref type = Interop.TypeOf(cell);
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
            inside.anchorMin = Interop.V2(0f, 0f);
            inside.anchorMax = Interop.V2(1f, 1f);
            inside.pivot = Interop.V2(0.5f, 0.5f);
            inside.offsetMin = inside.offsetMax = Interop.V2(0f, 0f);

            var line = new Line(cell, caption, rect, back, label);
            Lines[Interop.Key(cell)] = line;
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
        // other mods' tags that can sit in the bottom left corner too
        private static readonly string[] OtherTags = { "PriceIndexPriceTag", "BetterFleaMarker" };

        // something drawn in a cell, measured from the cell's bottom left
        private struct Box
        {
            public float Left, Bottom, Right, Top;
        }

        // A dark tab on the cell's edge, one stat a line. On the left it fills the corner item pictures leave empty.
        private sealed class Line
        {
            private const int SettleFrames = 10;
            // at the bottom, icons, counts and price tags come and go: look again every this many checks (half a second)
            private const int Looks = 4;
            // far past any cell
            private const float TooBig = 5000f;
            private static readonly Vector3s Corners = Interop.Vectors(4);
            private static readonly GameLists.List<Graphic> Graphics = new GameLists.List<Graphic>();
            private static readonly List<Box> Boxes = new List<Box>();

            public readonly GridItemView Cell;
            public readonly Ref CellKey;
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
            private int _look;
            // for the bottom left: the text, then the same in fewer lines, and their widths at size 1
            private readonly string[] _ways = new string[3];
            private readonly float[] _wide = new float[3];

            public Line(GridItemView cell, TextMeshProUGUI caption, RectTransform tab, Image back, TextMeshProUGUI label)
            {
                Cell = cell;
                CellKey = Interop.Key(cell);
                _caption = caption;
                _tab = tab;
                _back = back;
                _label = label;
                _object = tab.gameObject;
                _nameSize = caption.fontSize;
                _trading = cell.TryCast<TradingItemView>();
            }

            public bool Alive => Interop.Alive(Cell) && Interop.Alive(_label) && Interop.Alive(_caption);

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
                Array.Clear(_wide, 0, _wide.Length);
                _ways[0] = text;
                _ways[1] = tight == text ? null : tight;
                string flat = text.Replace(Stats.CellGap, " ");
                _ways[2] = flat == text || flat == tight ? null : flat;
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
                else if (AtBottom())
                {
                    _look = (_look + 1) % Looks;
                    if (_look == 0) PlaceBottom();
                }
                else if (OnLeft() != _onLeft) Place();
            }

            private void Place()
            {
                if (AtBottom())
                {
                    PlaceBottom();
                    return;
                }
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
                _tab.anchorMin = _tab.anchorMax = _tab.pivot = Interop.V2(side, 1f);
                _tab.sizeDelta = Interop.V2(tab, (lines * LineHeight + 2f * PadY) * size);
                var inside = _label.rectTransform;
                inside.offsetMin = Interop.V2(PadX * size, 0f);
                _tab.anchoredPosition = Interop.V2(_onLeft ? Edge : -Edge, -down);
            }

            // Bottom left, above whatever the game or another mod has in that corner and below the name or price.
            private void PlaceBottom()
            {
                var cellRect = Cell.transform.TryCast<RectTransform>();
                Rect cell = cellRect.rect;
                // not laid out yet, the next look gets it
                if (!(cell.width > 4f * Edge && cell.height > 4f * Edge)) return;
                FindBoxes(cellRect, cell);
                float full = _nameSize * Plugin.LineSize.Value / 100f;

                string text = _text;
                float size = 0f, tab = 0f, up = 0f;
                bool fitted = false;
                for (int i = 0; i < _ways.Length && size < full; i++)
                {
                    string way = _ways[i];
                    if (way == null) continue;
                    // the game may not have set the text up yet in the first frames
                    if (_settle > 0 || _wide[i] <= 0f) _wide[i] = Wide(way, full);
                    bool fits = Fit(way, _wide[i], full, cell, out float most, out float wide, out float at);
                    // nothing fits: the fewest lines
                    if (fits ? fitted && most <= size : fitted) continue;
                    fitted = fits;
                    text = way;
                    size = most;
                    tab = wide;
                    up = at;
                }

                if (text != _drawn) _label.text = _drawn = text;
                _label.fontSize = size;
                _tab.anchorMin = _tab.anchorMax = _tab.pivot = Interop.V2(0f, 0f);
                _tab.sizeDelta = Interop.V2(tab, TabHeight(text, size));
                _label.rectTransform.offsetMin = Interop.V2(PadX * size, 0f);
                _tab.anchoredPosition = Interop.V2(Edge, up);
            }

            private static float TabHeight(string text, float size) => (text.Split('\n').Length * LineHeight + 2f * PadY) * size;

            private float Wide(string text, float size)
            {
                if (text != _drawn) _label.text = _drawn = text;
                _label.fontSize = size;
                return _label.GetPreferredValues(text).x / size;
            }

            // The text size that fits, up to full, with the tab's width and how far up it goes. False when there's no room.
            private bool Fit(string text, float wide, float full, Rect cell, out float size, out float tab, out float up)
            {
                const int tries = 4;
                const float smallest = 0.6f;
                wide += 2f * PadX;
                float high = TabHeight(text, 1f);
                float least = full * smallest;
                size = Math.Min(full, (cell.width - 2f * Edge) / wide);
                for (int i = 0; ; i++)
                {
                    tab = wide * size;
                    float room = Room(tab, high * size, cell.height, out up);
                    if (high * size <= room + 0.01f) return true;
                    float smaller = room / high;
                    if (i == tries || smaller < least)
                    {
                        // no room at all: keep it readable and off the name
                        size = Math.Min(size, least);
                        tab = wide * size;
                        up = Math.Max(Edge, up + room - high * size);
                        return false;
                    }
                    size = smaller;
                }
            }

            // Free height for a tab this big, and where it starts.
            private float Room(float tab, float height, float cellHeight, out float up)
            {
                float ceiling = cellHeight - Edge;
                if (Priced()) ceiling = cellHeight - PriceRow * _nameSize;
                float right = Edge + tab;
                float middle = cellHeight / 2f - 0.5f;
                foreach (var box in Boxes)
                    if (box.Left < right && (box.Bottom + box.Top) / 2f >= middle) ceiling = Math.Min(ceiling, box.Bottom - RowGap);

                up = Edge;
                bool moved = true;
                // each box can push it up once
                for (int i = 0; moved && i <= Boxes.Count; i++)
                {
                    moved = false;
                    foreach (var box in Boxes)
                    {
                        if (box.Left >= right || (box.Bottom + box.Top) / 2f >= middle) continue;
                        if (box.Bottom >= up + height || box.Top + RowGap <= up) continue;
                        up = box.Top + RowGap;
                        moved = true;
                    }
                }
                return ceiling - up;
            }

            // Texts, the info panel's icons, a container's tag, "out of stock" and other mods' tags. Not the item's picture.
            private void FindBoxes(RectTransform cellRect, Rect cell)
            {
                Boxes.Clear();
                Ref tag = Interop.Key(Cell._tagColor);
                Transform info = Cell._infoPanel;
                var stock = _trading == null ? null : _trading._outOfStockPanel;
                Transform sold = stock != null && stock.activeInHierarchy ? stock.transform : null;
                Graphics.Clear();
                Cell.GetComponentsInChildren(Graphics);
                for (int i = 0; i < Graphics.Count; i++)
                {
                    var graphic = Graphics[i];
                    if (graphic == null || Interop.Same(graphic, _label) || !graphic.enabled || graphic.color.a <= 0.01f) continue;
                    var text = graphic.TryCast<TextMeshProUGUI>();
                    if (text != null)
                    {
                        if (string.IsNullOrEmpty(text.text)) continue;
                        Bounds bounds = text.textBounds;
                        var rect = text.rectTransform;
                        AddBox(cellRect, cell, rect.TransformPoint(bounds.min), rect.TransformPoint(bounds.max), false);
                        continue;
                    }
                    var place = graphic.transform;
                    if (Equals(Interop.Key(graphic), tag) || (info != null && place.IsChildOf(info)) || (sold != null && place.IsChildOf(sold)))
                        AddBox(cellRect, cell, graphic.rectTransform);
                }
                Graphics.Clear();
                foreach (string name in OtherTags)
                {
                    var other = Cell.transform.Find(name);
                    if (other != null && other.gameObject.activeInHierarchy) AddBox(cellRect, cell, other.TryCast<RectTransform>());
                }
            }

            private static void AddBox(RectTransform cellRect, Rect cell, RectTransform rect)
            {
                if (rect == null) return;
                rect.GetWorldCorners(Corners);
                AddBox(cellRect, cell, Corners[0], Corners[2], true);
            }

            private static void AddBox(RectTransform cellRect, Rect cell, Vector3 from, Vector3 to, bool picture)
            {
                Vector3 low = cellRect.InverseTransformPoint(from), high = cellRect.InverseTransformPoint(to);
                Box box;
                box.Left = Math.Min(low.x, high.x) - cell.x;
                box.Right = Math.Max(low.x, high.x) - cell.x;
                box.Bottom = Math.Min(low.y, high.y) - cell.y;
                box.Top = Math.Max(low.y, high.y) - cell.y;
                float width = box.Right - box.Left, height = box.Top - box.Bottom;
                // a text that isn't drawn yet can measure as billions, or NaN, which fails every test
                if (!(width > 0.01f && width < TooBig && height > 0.01f && height < TooBig && box.Right > 0f)) return;
                // shades over the whole cell
                if (picture && width >= cell.width / 2f && height >= cell.height / 2f) return;
                Boxes.Add(box);
            }

            private static bool AtBottom() => Plugin.LinePosition.Value == LinePlace.BottomLeft;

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
                Ref tag = Interop.Key(Cell._tagColor);
                // the quick-use number, top left
                var bind = Cell._bindPanel;
                Transform badge = bind != null && bind.gameObject.activeInHierarchy ? bind.transform : null;
                Graphics.Clear();
                Cell.GetComponentsInChildren(Graphics);
                for (int i = 0; i < Graphics.Count; i++)
                {
                    var graphic = Graphics[i];
                    if (graphic == null || Interop.Same(graphic, _label) || !graphic.enabled || graphic.color.a <= 0f) continue;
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
                        if (!Equals(Interop.Key(graphic), tag) && (badge == null || !graphic.transform.IsChildOf(badge))) continue;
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
