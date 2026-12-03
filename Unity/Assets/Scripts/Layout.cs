using System;
using System.Collections.Generic;
using System.Globalization;
using CoinChain.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoinChain.Game
{
    /// <summary>Screen geometry shared by every layout: canvas size in pt, safe area, profile, and rects of live elements
    /// (e.g. the board) that layouts refer to.</summary>
    public sealed class LayoutCtx
    {
        public float W = 390, H = 844;
        public Rect Safe = new Rect(0, 47, 390, 763);
        public bool Compact;
        public string Profile => Compact ? "compact" : "tall";
        public readonly Dictionary<string, Rect> Fixed = new Dictionary<string, Rect>();
    }

    /// <summary>One element of a layout: its resolved rect (pt, frame space, y down, before rotation) and the objects built
    /// for it. Object names are the layout ids.</summary>
    public sealed class LNode
    {
        public string Id, Type;
        public Dictionary<string, object> E0, E;          // as authored / merged for the profile + runtime patches
        public LNode Parent;
        public readonly List<LNode> Kids = new List<LNode>();
        public RectTransform Rt;
        public Image Img, Shadow, Fill;
        public RawImage Raw;
        public TextMeshProUGUI Text;
        public UiButton Button;
        public UiToggle Toggle;
        public LNode Label;                               // buttons, badges: their text node
        public Rect R, FaceR, Art;
        public float PtPerPx = 1f / 3f, K = 1f;
        public bool Built, InRotated;
        public string SpriteId;
        public float Value = -1f;
        public float OpticalDx;
        public string S(string key, string fallback = null) { object o; return E != null && E.TryGetValue(key, out o) && o != null ? Convert.ToString(o, CultureInfo.InvariantCulture) : fallback; }
        public bool Has(string key) { return E != null && E.ContainsKey(key) && E[key] != null; }
        public float F(string key, float fallback = 0f) { return Theme.F(E, key, fallback); }
        public bool Active => Rt != null && Rt.gameObject.activeSelf;
    }

    /// <summary>
    /// Builds a screen from a screens2 layout file (design/screens2/layout, copied by Tools/import-art.py) and keeps it laid
    /// out: geometry is a port of screens2/tools/render.py (anchors, pivots, insets, nx/ny on a background's art rect,
    /// center_between, per-profile overrides, includes and patches), so the running game reproduces the designer's renders.
    /// Element types: group, image, text, button, iconbutton, toggle, progress, badge, rect, board (a placeholder the board
    /// draws into). Game code binds content by id (Text/Show/SetSprite/Value) and may patch any key at run time (Patch).
    /// </summary>
    public sealed class Layout
    {
        static readonly Dictionary<string, Vector2> ANCH = new Dictionary<string, Vector2>
        {
            { "tl", new Vector2(0, 0) }, { "tc", new Vector2(.5f, 0) }, { "tr", new Vector2(1, 0) },
            { "ml", new Vector2(0, .5f) }, { "mc", new Vector2(.5f, .5f) }, { "mr", new Vector2(1, .5f) },
            { "bl", new Vector2(0, 1) }, { "bc", new Vector2(.5f, 1) }, { "br", new Vector2(1, 1) },
        };

        public readonly string Name;
        public readonly RectTransform Root;
        public readonly Dictionary<string, LNode> Nodes = new Dictionary<string, LNode>();
        public readonly List<LNode> Roots = new List<LNode>();          // every top-level element (base + own)
        readonly Dictionary<string, Dictionary<string, object>> patches = new Dictionary<string, Dictionary<string, object>>();
        readonly Dictionary<string, Rect> rects = new Dictionary<string, Rect>();
        LayoutCtx ctx;
        public Action<LNode> OnClick;                                   // default click handler (by node)

        public LNode this[string id] { get { LNode n; return Nodes.TryGetValue(id, out n) ? n : null; } }

        // ------------------------------------------------------------------ loading

        static Dictionary<string, object> LoadDoc(string file)
        {
            var t = Resources.Load<TextAsset>("CoinChainUI/layout/" + file.Replace(".json", ""));
            if (t == null) t = Resources.Load<TextAsset>("CoinChainScreens/" + file.Replace(".json", ""));
            if (t == null) { Debug.LogError("CoinChain: layout missing " + file); return new Dictionary<string, object> { { "elements", new List<object>() } }; }
            return (Dictionary<string, object>)MiniJson.Parse(t.text);
        }

        /// <summary>A screen layout. <paramref name="buildIncludes"/>: build the included base layers too (false = they only
        /// give geometry, e.g. the play screen under a popup); scrim layers (_scrim, _popup_play) are always built.</summary>
        public Layout(string screen, RectTransform parent, LayoutCtx c, bool buildIncludes, Action<Layout> beforeBuild = null)
        {
            Name = screen;
            ctx = c;
            Root = Ui.Stretch(Ui.Rect(screen, parent));
            var doc = LoadDoc(screen + ".json");
            var all = new List<KeyValuePair<Dictionary<string, object>, bool>>();
            if (doc.ContainsKey("include"))
                foreach (var inc in (List<object>)doc["include"])
                {
                    string f = (string)inc;
                    bool scrim = f.StartsWith("_scrim") || f.StartsWith("_popup");
                    foreach (var e in (List<object>)LoadDoc(f)["elements"]) all.Add(new KeyValuePair<Dictionary<string, object>, bool>(Clone((Dictionary<string, object>)e), buildIncludes || scrim));
                }
            if (doc.ContainsKey("patch"))
                foreach (var kv in (Dictionary<string, object>)doc["patch"])
                    foreach (var p in all) ApplyDocPatch(p.Key, kv.Key, (Dictionary<string, object>)kv.Value);
            foreach (var e in (List<object>)doc["elements"]) all.Add(new KeyValuePair<Dictionary<string, object>, bool>(Clone((Dictionary<string, object>)e), true));
            foreach (var p in all) Roots.Add(MakeNode(p.Key, null, p.Value));
            beforeBuild?.Invoke(this);
            Resolve();
            foreach (var r in Roots) BuildTree(r, Root);
            Apply();
        }

        /// <summary>Every element of a screen doc (includes and patches applied), by id, without children (design scenes).</summary>
        public static Dictionary<string, Dictionary<string, object>> DocElements(string screen)
        {
            var doc = LoadDoc(screen + ".json");
            var all = new List<Dictionary<string, object>>();
            if (doc.ContainsKey("include")) foreach (var inc in (List<object>)doc["include"]) foreach (var e in (List<object>)LoadDoc((string)inc)["elements"]) all.Add(Clone((Dictionary<string, object>)e));
            if (doc.ContainsKey("patch")) foreach (var kv in (Dictionary<string, object>)doc["patch"]) foreach (var e in all) ApplyDocPatch(e, kv.Key, (Dictionary<string, object>)kv.Value);
            foreach (var e in (List<object>)doc["elements"]) all.Add(Clone((Dictionary<string, object>)e));
            var r = new Dictionary<string, Dictionary<string, object>>();
            void Walk(Dictionary<string, object> e)
            {
                if (e.ContainsKey("id")) r[(string)e["id"]] = e;
                if (e.ContainsKey("children")) foreach (var c in (List<object>)e["children"]) Walk((Dictionary<string, object>)c);
            }
            foreach (var e in all) Walk(e);
            return r;
        }

        static void ApplyDocPatch(Dictionary<string, object> e, string id, Dictionary<string, object> patch)
        {
            if (e.ContainsKey("id") && (string)e["id"] == id) foreach (var kv in patch) e[kv.Key] = kv.Value;
            if (e.ContainsKey("children")) foreach (var c in (List<object>)e["children"]) ApplyDocPatch((Dictionary<string, object>)c, id, patch);
        }

        public static Dictionary<string, object> Clone(Dictionary<string, object> d)
        {
            var r = new Dictionary<string, object>();
            foreach (var kv in d) r[kv.Key] = CloneVal(kv.Value);
            return r;
        }

        static object CloneVal(object v)
        {
            if (v is Dictionary<string, object> d) return Clone(d);
            if (v is List<object> l) { var r = new List<object>(l.Count); foreach (var x in l) r.Add(CloneVal(x)); return r; }
            return v;
        }

        LNode MakeNode(Dictionary<string, object> e, LNode parent, bool build)
        {
            var n = new LNode { E0 = e, Parent = parent, Built = build };
            n.Id = e.ContainsKey("id") ? (string)e["id"] : "n" + Nodes.Count;
            n.Type = e.ContainsKey("type") ? (string)e["type"] : "group";
            Nodes[n.Id] = n;
            if (e.ContainsKey("children"))
                foreach (var c in (List<object>)e["children"]) n.Kids.Add(MakeNode((Dictionary<string, object>)c, n, build));
            return n;
        }

        /// <summary>Add an element (e.g. a clone of a template) at run time. Call Relayout afterwards.</summary>
        public LNode Add(Dictionary<string, object> e, LNode parent)
        {
            var n = MakeNode(e, parent, true);
            if (parent != null) parent.Kids.Add(n); else Roots.Add(n);
            Resolve();
            BuildTree(n, parent != null ? UnityParent(n) : Root);
            Apply();
            return n;
        }

        public void Remove(LNode n)
        {
            if (n == null) return;
            foreach (var k in n.Kids.ToArray()) Remove(k);
            Nodes.Remove(n.Id);
            if (n.Parent != null) n.Parent.Kids.Remove(n); else Roots.Remove(n);
            if (n.Rt != null) UnityEngine.Object.Destroy(n.Rt.gameObject);
        }

        // ------------------------------------------------------------------ patches

        /// <summary>Override a layout key for this element at run time (after the profile override), e.g. Patch("g2", "hidden", true).
        /// null drops the runtime override; "~" removes the authored key.</summary>
        public void Patch(string id, string key, object value)
        {
            Dictionary<string, object> p;
            if (!patches.TryGetValue(id, out p)) patches[id] = p = new Dictionary<string, object>();
            if (value == null) p.Remove(key); else p[key] = value;
        }

        public void SetCtx(LayoutCtx c) { ctx = c; }

        public void Relayout() { Resolve(); Apply(); }

        // ------------------------------------------------------------------ geometry (render.py geom)

        Dictionary<string, object> Merged(LNode n)
        {
            var e = new Dictionary<string, object>();
            foreach (var kv in n.E0) if (kv.Key != "tall" && kv.Key != "compact" && kv.Key != "children") e[kv.Key] = kv.Value;
            object ov;
            if (n.E0.TryGetValue(ctx.Profile, out ov) && ov is Dictionary<string, object> od) foreach (var kv in od) e[kv.Key] = kv.Value;
            Dictionary<string, object> p;
            if (patches.TryGetValue(n.Id, out p))
            {
                foreach (var kv in p)
                {
                    if (kv.Key == "tall" || kv.Key == "compact") continue;
                    if (kv.Value is string sv && sv == "~") e.Remove(kv.Key); else e[kv.Key] = kv.Value;
                }
                // a patch for one profile only: Patch(id, "tall", { key: value })
                if (p.TryGetValue(ctx.Profile, out ov) && ov is Dictionary<string, object> pp) foreach (var kv in pp) e[kv.Key] = kv.Value;
            }
            return e;
        }

        void Resolve()
        {
            rects.Clear();
            rects["screen"] = new Rect(0, 0, ctx.W, ctx.H);
            rects["safe"] = ctx.Safe;
            foreach (var kv in ctx.Fixed) rects[kv.Key] = kv.Value;
            foreach (var r in Roots) ResolveTree(r, "safe", false);
        }

        void ResolveTree(LNode n, string parentId, bool rotated)
        {
            n.E = Merged(n);
            n.InRotated = rotated;
            string pid = n.S("parent") ?? parentId;
            Rect P;
            if (!rects.TryGetValue(pid, out P)) P = rects.ContainsKey(parentId) ? rects[parentId] : rects["safe"];
            n.SpriteId = n.S("sprite") ?? (n.Type == "progress" ? Theme.Str("components.progress.track", "progress_track") : n.Type == "badge" ? Theme.Str("components.badge.sprite", "badge") : null);
            n.R = Geom(n, P);
            if (ctx.Fixed.ContainsKey(n.Id)) n.R = ctx.Fixed[n.Id];
            rects[n.Id] = n.R;
            ComputeFace(n);
            if (n.FaceR.width > 0) rects[n.Id + ".face"] = n.FaceR;
            if (n.Art.width > 0) rects[n.Id + ".art"] = n.Art;
            if (n.Type == "board") BoardCells(n);
            bool rot = rotated || Math.Abs(n.F("rotate")) > 0.001f;
            foreach (var k in n.Kids) ResolveTree(k, n.Id, rot);
        }

        void BoardCells(LNode n)
        {
            if (!n.E.ContainsKey("cells")) return;
            var rows = (List<object>)n.E["cells"];
            int nr = rows.Count, nc = ((string)rows[0]).Split(' ').Length;
            float fp = Theme.Num("components.board.frame_pt", 14f), cell = (n.R.width - 2 * fp) / nc;
            for (int r = 0; r < nr; r++)
                for (int c = 0; c < nc; c++)
                    rects[n.Id + ":" + r + ":" + c] = new Rect(n.R.x + fp + c * cell, n.R.y + fp + r * cell, cell, cell);
        }

        static Vector2 Anchor(string code, Vector2 fallback)
        {
            Vector2 v;
            return code != null && ANCH.TryGetValue(code, out v) ? v : fallback;
        }

        Vector2 PivotOf(LNode n, string anchor)
        {
            object pv;
            if (n.E.TryGetValue("pivot", out pv) && pv is List<object> l) return new Vector2(Convert.ToSingle(l[0], CultureInfo.InvariantCulture), Convert.ToSingle(l[1], CultureInfo.InvariantCulture));
            return Anchor(n.S("pivot") ?? anchor, Vector2.zero);
        }

        Rect Geom(LNode n, Rect P)
        {
            var e = n.E;
            if (n.Type == "rect" && !e.ContainsKey("w") && !e.ContainsKey("insetx")) return P;   // scrims cover their parent (the screen)
            string a = n.S("anchor", "tl");
            Vector2 an = Anchor(a, Vector2.zero), pv = PivotOf(n, a);
            float? w = e.ContainsKey("w") ? n.F("w") : (float?)null, h = e.ContainsKey("h") ? n.F("h") : (float?)null;
            // type-specific sizes (render.py builders)
            switch (n.Type)
            {
                case "iconbutton":
                    { float sz = n.F("size", 48); if (w == null) w = sz; if (h == null) h = sz; break; }
                case "badge":
                    { float sz = n.F("size", Theme.Num("components.badge.size", 24)); w = sz; h = sz; break; }
                case "toggle":
                    if (w == null) w = Theme.Num("components.toggle.w", 80); if (h == null) h = Theme.Num("components.toggle.h", 32); break;
                case "button":
                    {
                        string size = n.S("size", "L");
                        if (h == null) h = Theme.Num("button." + size + ".h", 64);
                        if (w == null && !e.ContainsKey("insetx"))
                        {
                            float lw = MeasureLabel(n), minW = Theme.Num("button." + size + ".min_w", 96), pad = Theme.Num("button." + size + ".pad_x", 16);
                            w = Mathf.Max(minW, Mathf.Ceil((lw + 2 * pad) / 4f) * 4f);
                        }
                        break;
                    }
                case "board":
                    {
                        float fp = Theme.Num("components.board.frame_pt", 14f), margin = Theme.Num("components.board.margin", 8f);
                        if (w == null) w = P.width - 2 * margin;
                        var rows = e.ContainsKey("cells") ? (List<object>)e["cells"] : null;
                        int nr = rows != null ? rows.Count : 7, nc = rows != null ? ((string)rows[0]).Split(' ').Length : 6;
                        float cell = (w.Value - 2 * fp) / nc;
                        h = nr * cell + 2 * fp;
                        break;
                    }
                case "text":
                    if (w == null && !e.ContainsKey("insetx") && n.Text != null) w = n.Text.GetPreferredValues(n.Text.text).x + 2;
                    if (h == null && !e.ContainsKey("insety")) h = StyleOf(n).Line;
                    break;
            }
            if (e.ContainsKey("nw")) w = n.F("nw") * P.width;
            var info = Theme.I(n.SpriteId);
            if (info != null && !info.IsNine && n.Type == "image")
            {
                float asp = info.LayoutAspect;
                if (w == null && h != null && !e.ContainsKey("insetx")) w = h * asp;
                if (h == null && w != null && !e.ContainsKey("insety")) h = w / asp;
            }
            float x, y, ww = w ?? 0, hh = h ?? 0;
            if (e.ContainsKey("insetx")) { var l = (List<object>)e["insetx"]; float il = Convert.ToSingle(l[0]), ir = Convert.ToSingle(l[1]); x = P.x + il; ww = P.width - il - ir; }
            else if (e.ContainsKey("nx")) x = P.x + n.F("nx") * P.width + n.F("x") - pv.x * ww;
            else x = P.x + an.x * P.width + n.F("x") - pv.x * ww;
            if (info != null && !info.IsNine && n.Type == "image" && e.ContainsKey("insetx") && !e.ContainsKey("h") && !e.ContainsKey("insety")) hh = ww / info.LayoutAspect;
            if (e.ContainsKey("insety")) { var l = (List<object>)e["insety"]; float it = Convert.ToSingle(l[0]), ib = Convert.ToSingle(l[1]); y = P.y + it; hh = P.height - it - ib; }
            else if (e.ContainsKey("ny")) y = P.y + n.F("ny") * P.height + n.F("y") - pv.y * hh;
            else if (e.ContainsKey("center_between"))
            {
                var cb = (List<object>)e["center_between"];
                Rect A, B;
                rects.TryGetValue((string)cb[0], out A);
                rects.TryGetValue((string)cb[1], out B);
                y = (A.yMax + B.y) / 2f - hh / 2f + n.F("y");
            }
            else y = P.y + an.y * P.height + n.F("y") - pv.y * hh;
            return new Rect(x, y, ww, hh);
        }

        void ComputeFace(LNode n)
        {
            n.FaceR = new Rect();
            n.Art = new Rect();
            var info = Theme.I(n.SpriteId);
            string type = n.Type;
            var bgi = Theme.B(n.SpriteId);
            if (bgi != null)
            {
                // full-screen art, cover fit: the art rect (children with nx / ny sit on it)
                float sc = Mathf.Max(n.R.width / bgi.W, n.R.height / bgi.H) * n.F("zoom", 1f);
                Vector2 focus = new Vector2(.5f, .5f);
                if (n.E.ContainsKey("focus") && n.E["focus"] is List<object> fl) focus = new Vector2(Convert.ToSingle(fl[0]), Convert.ToSingle(fl[1]));
                n.Art = new Rect(n.R.x + (n.R.width - bgi.W * sc) * focus.x, n.R.y + (n.R.height - bgi.H * sc) * focus.y, bgi.W * sc, bgi.H * sc);
                n.FaceR = n.R;
                return;
            }
            if (type == "button")
            {
                var sid = ButtonSprite(n, "idle");
                info = Theme.I(sid);
                if (info == null) { n.FaceR = n.R; return; }
                n.K = n.R.height * Theme.Scale / info.BodyH;
                n.PtPerPx = n.K / Theme.Scale;
                n.FaceR = Theme.Face(sid, n.R, n.PtPerPx);
                return;
            }
            if (info == null) { n.FaceR = n.R; return; }
            if (info.IsNine && n.E.ContainsKey("nine") && !(bool)n.E["nine"]) { }
            else if (info.IsNine || type == "progress")
            {
                n.K = SliceK(n, info);
                n.PtPerPx = n.K / Theme.Scale;
                n.FaceR = Theme.Face(n.SpriteId, n.R, n.PtPerPx);
                return;
            }
            string fit = n.S("fit", "fill");
            if (fit == "cover" || fit == "contain")
            {
                float bw = info.BodyW, bh = info.BodyH;
                float sc = fit == "cover" ? Mathf.Max(n.R.width / bw, n.R.height / bh) : Mathf.Min(n.R.width / bw, n.R.height / bh);
                Vector2 focus = new Vector2(.5f, .5f);
                if (n.E.ContainsKey("focus") && n.E["focus"] is List<object> fl) focus = new Vector2(Convert.ToSingle(fl[0]), Convert.ToSingle(fl[1]));
                n.Art = new Rect(n.R.x + (n.R.width - bw * sc) * focus.x, n.R.y + (n.R.height - bh * sc) * focus.y, bw * sc, bh * sc);
                n.PtPerPx = sc;
                n.FaceR = Theme.Face(n.SpriteId, n.Art, sc);
                return;
            }
            n.PtPerPx = n.R.width / Mathf.Max(1f, info.BodyW);
            n.FaceR = Theme.Face(n.SpriteId, n.R, n.PtPerPx);
        }

        static float SliceK(LNode n, Theme.Info info)
        {
            object ss = n.E.ContainsKey("slice_scale") ? n.E["slice_scale"] : "height";
            if (ss is string s)
            {
                if (s == "min") return Mathf.Min(n.R.height * Theme.Scale / info.BodyH, n.R.width * Theme.Scale / info.BodyW);
                return n.R.height * Theme.Scale / info.BodyH;
            }
            return info.K > 0 ? info.K : Convert.ToSingle(ss, CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------ building

        RectTransform UnityParent(LNode n)
        {
            string pid = n.S("parent");
            if (pid != null)
            {
                string baseId = pid.Contains(":") ? pid.Substring(0, pid.IndexOf(':')) : pid.EndsWith(".face") || pid.EndsWith(".art") ? pid.Substring(0, pid.LastIndexOf('.')) : pid;
                LNode p;
                if (pid != "screen" && pid != "safe" && Nodes.TryGetValue(baseId, out p) && p.Rt != null) return p.Rt;
                if (n.Parent == null || pid == "screen" || pid == "safe") return Root;
            }
            return n.Parent != null && n.Parent.Rt != null ? n.Parent.Rt : Root;
        }

        LNode UnityParentNode(LNode n)
        {
            string pid = n.S("parent");
            if (pid != null)
            {
                string baseId = pid.Contains(":") ? pid.Substring(0, pid.IndexOf(':')) : pid.EndsWith(".face") || pid.EndsWith(".art") ? pid.Substring(0, pid.LastIndexOf('.')) : pid;
                LNode p;
                if (pid != "screen" && pid != "safe" && Nodes.TryGetValue(baseId, out p) && p.Rt != null) return p;
                if (n.Parent == null || pid == "screen" || pid == "safe") return null;
            }
            return n.Parent != null && n.Parent.Rt != null ? n.Parent : null;
        }

        void BuildTree(LNode n, RectTransform parent)
        {
            if (n.Built)
            {
                n.E = n.E ?? Merged(n);
                Build(n, UnityParent(n));
            }
            foreach (var k in n.Kids) BuildTree(k, n.Rt ?? parent);
        }

        void Build(LNode n, RectTransform parent)
        {
            n.Rt = Ui.Rect(n.Id, parent);
            n.Rt.anchorMin = n.Rt.anchorMax = new Vector2(0, 1);
            n.Rt.pivot = new Vector2(0.5f, 0.5f);
            switch (n.Type)
            {
                case "image": BuildImage(n); break;
                case "text": BuildText(n); break;
                case "button": BuildButton(n); break;
                case "iconbutton": BuildIconButton(n); break;
                case "toggle": BuildToggle(n); break;
                case "progress": BuildProgress(n); break;
                case "badge": BuildBadge(n); break;
                case "rect":
                    {
                        var img = n.Rt.gameObject.AddComponent<Image>();
                        img.sprite = Art.White;
                        var fill = (Dictionary<string, object>)n.E["fill"];
                        img.color = Theme.C((string)fill["color"], Theme.F(fill, "opacity", 1f));
                        img.raycastTarget = n.S("role") != "coach.scrim";
                        n.Img = img;
                        break;
                    }
            }
            if (n.Has("interactive") && (bool)n.E["interactive"] && n.Button == null && n.Toggle == null && n.Type != "toggle")
            {
                var b = n.Rt.gameObject.AddComponent<UiButton>();
                b.Bg = n.Img;
                b.PressScale = n.Type == "group" ? 0.96f : 0.92f;
                n.Button = b;
                AddHit(n, n.F("hit", 44));
                var nn = n;
                b.OnClick = () => OnClick?.Invoke(nn);
            }
            if (n.Has("hidden") && (bool)n.E["hidden"]) n.Rt.gameObject.SetActive(false);
        }

        /// <summary>A transparent raycast target so the touch area is at least <paramref name="size"/> pt.</summary>
        static void AddHit(LNode n, float size)
        {
            var hit = Ui.Image("Hit", n.Rt, Art.White, new Color(1, 1, 1, 0), true);
            var r = hit.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(.5f, .5f);
            r.pivot = new Vector2(.5f, .5f);
            r.anchoredPosition = Vector2.zero;
            r.sizeDelta = new Vector2(Mathf.Max(size, n.R.width), Mathf.Max(size, n.R.height));
            r.SetAsFirstSibling();
        }

        Image NewImage(LNode n, string name, bool withShadow, string elev)
        {
            Image img;
            string sh = elev != null && n.SpriteId != null ? n.SpriteId + "__" + elev : null;
            if (withShadow && sh != null && Theme.Has(sh))
            {
                n.Shadow = Ui.Image("Shadow", n.Rt, Theme.S(sh), Theme.C(Theme.Str("elevation." + elev + ".color", "navy")));
                n.Shadow.raycastTarget = false;
                img = Ui.Image(name, n.Rt, null);
            }
            else if (n.Rt.GetComponent<Graphic>() == null) img = n.Rt.gameObject.AddComponent<Image>();
            else img = Ui.Image(name, n.Rt, null);
            img.raycastTarget = false;
            return img;
        }

        void BuildImage(LNode n)
        {
            var info = Theme.I(n.SpriteId);
            var bg = Theme.B(n.SpriteId);
            if (bg != null || (n.SpriteId != null && n.SpriteId.StartsWith("bg_")))
            {
                n.Raw = n.Rt.gameObject.AddComponent<RawImage>();
                n.Raw.raycastTarget = false;
                return;
            }
            n.Img = NewImage(n, "Img", true, n.S("elev"));
            SetSpriteOn(n, n.SpriteId);
        }

        public static void SetSpriteOn(LNode n, string sid)
        {
            n.SpriteId = sid;
            var img = n.Img;
            if (img == null) return;
            var info = Theme.I(sid);
            img.sprite = Theme.S(sid);
            img.enabled = img.sprite != null;
            bool nine = info != null && info.IsNine && !(n.Has("nine") && !(bool)n.E["nine"]);
            img.type = nine ? Image.Type.Sliced : Image.Type.Simple;
            img.preserveAspect = !nine && (n.S("fit") == "contain" || (info != null && Mathf.Abs(info.LayoutAspect - info.Aspect) > 0.02f * info.Aspect));
            if (n.Has("flipx") && (bool)n.E["flipx"]) img.rectTransform.localScale = new Vector3(-1, 1, 1);
            float op = n.F("opacity", 1f);
            img.color = new Color(1, 1, 1, op);
            if (n.Has("tint") && n.E["tint"] is Dictionary<string, object> tint)
            {
                float amt = Theme.F(tint, "amount", 0.5f);
                if ((string)tint["mode"] == "desat") img.material = UiShaders.Desat(amt);
                else img.color = Color.Lerp(Color.white, Theme.C((string)tint["color"]), amt) * new Color(1, 1, 1, op);
            }
            else img.material = null;
            if (n.Shadow != null)
            {
                string sh = sid + "__" + (Theme.I(n.Shadow.sprite != null ? n.Shadow.sprite.name : "")?.Elev ?? n.S("elev"));
                if (!Theme.Has(sh)) sh = null;
                n.Shadow.enabled = sh != null;
                if (sh != null) { n.Shadow.sprite = Theme.S(sh); n.Shadow.type = Theme.I(sh).IsNine ? Image.Type.Sliced : Image.Type.Simple; }
            }
        }

        public static Theme.Style StyleOf(LNode n)
        {
            var ctxCompact = CurrentCompact;
            var st = Theme.Type(n.S("style", n.Type == "text" ? "body" : "body"), ctxCompact);
            if (n.Has("color")) st.Color = Theme.C(n.S("color"));
            if (n.E.ContainsKey("style_over") && n.E["style_over"] is Dictionary<string, object> so)
            {
                if (so.ContainsKey("size")) st.Size = Theme.F(so, "size");
                if (so.ContainsKey("line")) st.Line = Theme.F(so, "line");
                if (so.ContainsKey("stroke") && so["stroke"] is Dictionary<string, object> s) { st.StrokeW = Theme.F(s, "w"); st.StrokeColor = Theme.C((string)s["color"]); }
            }
            return st;
        }

        public static bool CurrentCompact;

        void BuildText(LNode n)
        {
            n.Text = TextKit.Make(n.Rt, StyleOf(n));
            n.Text.text = n.S("text", "");
        }

        float MeasureLabel(LNode n)
        {
            string size = n.S("size", "L");
            var st = Theme.Type(n.S("style", Theme.Str("button." + size + ".style", "button_l")), ctx.Compact);
            return TextKit.Width(n.S("label", ""), st);
        }

        static string ButtonSprite(LNode n, string state)
        {
            string variant = n.S("variant", "primary");
            if (variant == "tertiary") return null;
            if (state == "disabled") return Theme.Str("button.variants." + variant + ".disabled");
            return Theme.Str("button.variants." + variant + (state == "pressed" ? ".pressed" : ".sprite"));
        }

        void BuildButton(LNode n)
        {
            string variant = n.S("variant", "primary"), size = n.S("size", "L");
            n.SpriteId = ButtonSprite(n, "idle");
            if (n.SpriteId != null) { n.Img = NewImage(n, "Img", true, n.S("elev", "control")); n.Img.sprite = Theme.S(n.SpriteId); n.Img.type = Image.Type.Sliced; n.Img.raycastTarget = true; }
            var st = Theme.Type(n.S("style", Theme.Str("button." + size + ".style", "button_l")), ctx.Compact);
            string lc = Theme.Str("button.variants." + variant + ".label_color", "white"), stroke = Theme.Str("button.variants." + variant + ".stroke");
            st.Color = Theme.C(lc);
            if (stroke != null) { if (st.StrokeW <= 0) st.StrokeW = 2; st.StrokeColor = Theme.C(stroke); } else st.StrokeW = 0;
            var lab = new LNode { Id = n.Id + ".label", Type = "text", Parent = n, E0 = new Dictionary<string, object>(), Built = true };
            lab.E = new Dictionary<string, object> { { "align", "center" }, { "center_in", "parent_face" } };
            lab.Rt = Ui.Rect("Label", n.Rt);
            lab.Rt.anchorMin = lab.Rt.anchorMax = new Vector2(0, 1);
            lab.Rt.pivot = new Vector2(.5f, .5f);
            lab.Text = TextKit.Make(lab.Rt, st);
            lab.Text.text = n.S("label", "");
            n.Label = lab;
            var b = n.Rt.gameObject.AddComponent<UiButton>();
            b.Bg = n.Img;
            if (n.SpriteId != null) { b.Normal = Theme.S(n.SpriteId); b.Pressed = Theme.S(ButtonSprite(n, "pressed")); b.Disabled = Theme.S(ButtonSprite(n, "disabled")); }
            else
            {
                // tertiary: no fill; a transparent touch area the size of the button
                var hit = n.Rt.gameObject.AddComponent<Image>();
                hit.sprite = Art.White; hit.color = new Color(1, 1, 1, 0); hit.raycastTarget = true;
                b.Bg = null;
            }
            b.Label = lab.Text;
            b.LabelStyle = st;
            b.PressScale = 0.94f;
            n.Button = b;
            var nn = n;
            b.OnClick = () => OnClick?.Invoke(nn);
            if (n.R.height < 44 || n.R.width < 44) AddHit(n, 44);
        }

        void BuildIconButton(LNode n)
        {
            n.Img = NewImage(n, "Img", true, n.S("elev", "control"));
            n.Img.sprite = Theme.S(n.SpriteId);
            n.Img.raycastTarget = true;
            var b = n.Rt.gameObject.AddComponent<UiButton>();
            b.Bg = n.Img;
            b.PressScale = 0.92f;
            b.DisabledAlpha = 0.4f;
            n.Button = b;
            var nn = n;
            b.OnClick = () => OnClick?.Invoke(nn);
            AddHit(n, n.F("hit", Mathf.Max(44f, n.F("size", 48))));
        }

        void BuildToggle(LNode n)
        {
            var t = n.Rt.gameObject.AddComponent<UiToggle>();
            t.Off = Ui.Image("Off", n.Rt, Theme.S(Theme.Str("components.toggle.off", "toggle_off")));
            t.On = Ui.Image("On", n.Rt, Theme.S(Theme.Str("components.toggle.on", "toggle_on")));
            foreach (var i in new[] { t.On, t.Off }) { i.preserveAspect = true; Ui.Stretch(i.rectTransform); i.rectTransform.pivot = new Vector2(.5f, .5f); }
            n.Toggle = t;
            AddHit(n, n.F("hit", Theme.Num("components.toggle.hit", 44)));
            t.SetVisual(!n.Has("on") || (bool)n.E["on"], false);
        }

        void BuildProgress(LNode n)
        {
            n.SpriteId = Theme.Str("components.progress.track", "progress_track");
            n.Img = n.Rt.gameObject.AddComponent<Image>();
            n.Img.sprite = Theme.S(n.SpriteId);
            n.Img.type = Image.Type.Sliced;
            n.Img.raycastTarget = false;
            n.Fill = Ui.Image("Fill", n.Rt, Theme.S(Theme.Str("components.progress.fill", "progress_fill")));
            n.Fill.type = Image.Type.Sliced;
            n.Value = n.F("value", 0.5f);
        }

        void BuildBadge(LNode n)
        {
            if (n.SpriteId == null) n.SpriteId = Theme.Str("components.badge.sprite", "badge");
            n.Img = n.Rt.gameObject.AddComponent<Image>();
            n.Img.sprite = Theme.S(n.SpriteId);
            n.Img.raycastTarget = false;
            if (n.E.ContainsKey("text"))
            {
                var st = Theme.Type("caption", ctx.Compact);
                st.Color = Color.white;
                st.Tracking = 0;
                if (!n.E.ContainsKey("text_stroke")) { st.StrokeW = 1; st.StrokeColor = Theme.C("coral_ink"); }
                else if (n.E["text_stroke"] is Dictionary<string, object> ts) { st.StrokeW = Theme.F(ts, "w"); st.StrokeColor = Theme.C((string)ts["color"]); }
                else st.StrokeW = 0;
                var lab = new LNode { Id = n.Id + ".label", Type = "text", Parent = n, E0 = new Dictionary<string, object>(), Built = true };
                lab.E = new Dictionary<string, object> { { "align", "center" }, { "center_in", "parent_face" } };
                lab.Rt = Ui.Rect("Label", n.Rt);
                lab.Rt.anchorMin = lab.Rt.anchorMax = new Vector2(0, 1);
                lab.Rt.pivot = new Vector2(.5f, .5f);
                lab.Text = TextKit.Make(lab.Rt, st);
                lab.Text.text = n.S("text");
                n.Label = lab;
            }
        }

        // ------------------------------------------------------------------ applying geometry

        void Apply()
        {
            foreach (var r in Roots) ApplyTree(r);
        }

        void ApplyTree(LNode n)
        {
            if (n.Rt != null) Place(n);
            foreach (var k in n.Kids) ApplyTree(k);
        }

        void Place(LNode n)
        {
            var pn = UnityParentNode(n);
            Rect P = pn != null ? pn.R : new Rect(0, 0, ctx.W, ctx.H);
            var rt = n.Rt;
            if (n.Type == "image" && n.Raw != null)
            {
                // full-screen background with cover fit: the rect is the screen, uvRect crops the art
                rt.sizeDelta = new Vector2(n.R.width, n.R.height);
                rt.anchoredPosition = new Vector2(n.R.center.x - P.x, -(n.R.center.y - P.y));
                var tex = n.SpriteId != null ? Theme.Background(n.SpriteId) : null;
                n.Raw.texture = tex;
                var bg = Theme.B(n.SpriteId);
                if (bg != null)
                {
                    float sc = Mathf.Max(n.R.width / bg.W, n.R.height / bg.H) * n.F("zoom", 1f);
                    Vector2 focus = new Vector2(.5f, .5f);
                    if (n.E.ContainsKey("focus") && n.E["focus"] is List<object> fl) focus = new Vector2(Convert.ToSingle(fl[0]), Convert.ToSingle(fl[1]));
                    float aw = bg.W * sc, ah = bg.H * sc;
                    n.Art = new Rect(n.R.x + (n.R.width - aw) * focus.x, n.R.y + (n.R.height - ah) * focus.y, aw, ah);
                    float u0 = (n.R.x - n.Art.x) / aw, v0 = (n.R.y - n.Art.y) / ah;
                    n.Raw.uvRect = new Rect(u0, 1f - v0 - n.R.height / ah, n.R.width / aw, n.R.height / ah);
                    rects[n.Id + ".art"] = n.Art;
                }
                return;
            }
            rt.sizeDelta = new Vector2(n.R.width, n.R.height);
            rt.anchoredPosition = new Vector2(n.R.center.x - P.x, -(n.R.center.y - P.y));
            float rot = n.F("rotate");
            rt.localEulerAngles = new Vector3(0, 0, n.InRotated ? 0f : -rot);
            if (n.Img != null && n.Img.type == Image.Type.Sliced) n.Img.pixelsPerUnitMultiplier = 1f / Mathf.Max(0.01f, n.K);
            if (n.Img != null && n.Img.rectTransform != rt) Ui.Stretch(n.Img.rectTransform).pivot = new Vector2(.5f, .5f);
            if (n.Img != null && n.Img.rectTransform != rt)
            {
                bool fx = n.Has("flipx") && (bool)n.E["flipx"], fy = n.Has("flipy") && (bool)n.E["flipy"];
                if (fx || fy) n.Img.rectTransform.localScale = new Vector3(fx ? -1 : 1, fy ? -1 : 1, 1);
                if (n.Shadow != null) n.Shadow.rectTransform.localScale = new Vector3(fx ? -1 : 1, fy ? -1 : 1, 1);
            }
            if (n.Shadow != null) PlaceShadow(n);
            switch (n.Type)
            {
                case "text": TextKit.Layout(n, BoxFor(n)); break;
                case "button":
                case "badge":
                    if (n.Label != null) { n.Label.R = n.R; TextKit.Layout(n.Label, LocalFace(n)); }
                    break;
                case "progress": PlaceProgress(n); break;
            }
            foreach (Transform c in rt) if (c.name == "Hit") { var hr = (RectTransform)c; float hs = n.Type == "toggle" ? n.F("hit", 44) : n.F("hit", 44); hr.sizeDelta = new Vector2(Mathf.Max(hs, n.R.width), Mathf.Max(hs, n.R.height)); }
        }

        /// <summary>The text box in the node's parent space: the parent's face (center_in parent_face) or the node rect.</summary>
        Rect BoxFor(LNode n)
        {
            if (n.S("center_in") == "parent_face" && n.Parent != null) return n.Parent.FaceR;
            return n.R;
        }

        static Rect LocalFace(LNode n) { return n.FaceR.width > 0 ? n.FaceR : n.R; }

        void PlaceShadow(LNode n)
        {
            var sh = Theme.I(n.Shadow.sprite != null ? n.Shadow.sprite.name : null);
            if (sh == null) { n.Shadow.enabled = false; return; }
            string elev = sh.Elev;
            var e = Theme.E(elev);
            float pad = sh.Pad * n.PtPerPx;
            var r = n.Shadow.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(.5f, .5f);
            r.pivot = new Vector2(.5f, .5f);
            r.sizeDelta = new Vector2(n.R.width + 2 * pad, n.R.height + 2 * pad);
            r.anchoredPosition = new Vector2(e != null ? e.Dx : 0, -(e != null ? e.Dy : 0));
            n.Shadow.color = e != null ? e.Color : Color.black;
            if (sh.IsNine) { n.Shadow.type = Image.Type.Sliced; n.Shadow.pixelsPerUnitMultiplier = sh.Ds / Mathf.Max(0.01f, n.K); }
            r.SetAsFirstSibling();
        }

        void PlaceProgress(LNode n)
        {
            var tb = Theme.I(n.SpriteId);
            if (tb == null) return;
            float k = n.R.height * Theme.Scale / tb.BodyH;
            n.K = k;
            n.Img.pixelsPerUnitMultiplier = 1f / k;
            float ix = (15.9f - tb.Body[0]) * k / Theme.Scale, iy = (14.0f - tb.Body[1]) * k / Theme.Scale;
            var inner = new Rect(ix, iy, n.R.width - 2 * ix, n.R.height - 2 * iy);
            float v = Mathf.Clamp01(n.Value);
            float fw = Mathf.Max(inner.height, inner.width * v);
            var fr = n.Fill.rectTransform;
            fr.anchorMin = fr.anchorMax = new Vector2(0, 1);
            fr.pivot = new Vector2(0, 1);
            fr.anchoredPosition = new Vector2(inner.x, -inner.y);
            fr.sizeDelta = new Vector2(fw, inner.height);
            var fi = Theme.I(Theme.Str("components.progress.fill", "progress_fill"));
            if (fi != null) n.Fill.pixelsPerUnitMultiplier = fi.BodyH / (inner.height * Theme.Scale);
            n.Fill.enabled = v > 0.0005f;
        }

        // ------------------------------------------------------------------ binding helpers

        public TextMeshProUGUI Text(string id, string text)
        {
            var n = this[id];
            if (n == null) return null;
            var t = n.Text ?? (n.Label != null ? n.Label.Text : null);
            if (t == null) return null;
            if (t.text != text)
            {
                t.text = text;
                if (n.Text != null && n.Rt != null) TextKit.Layout(n, BoxFor(n));
                else if (n.Label != null) TextKit.Layout(n.Label, LocalFace(n));
            }
            return t;
        }

        public void Show(string id, bool on)
        {
            var n = this[id];
            if (n != null && n.Rt != null && n.Rt.gameObject.activeSelf != on) n.Rt.gameObject.SetActive(on);
        }

        public void SetSprite(string id, string sprite)
        {
            var n = this[id];
            if (n == null) return;
            if (n.Raw != null) { n.SpriteId = sprite; Patch(id, "sprite", sprite); Place(n); return; }
            Patch(id, "sprite", sprite);
            SetSpriteOn(n, sprite);
        }

        public void SetValue(string id, float v)
        {
            var n = this[id];
            if (n == null || n.Fill == null) return;
            n.Value = v;
            PlaceProgress(n);
        }

        /// <summary>Change a button's variant (primary / secondary / neutral) after it was built.</summary>
        public void SetVariant(string id, string variant)
        {
            var n = this[id];
            if (n == null || n.Type != "button" || n.Button == null) return;
            n.E0["variant"] = variant;
            n.E = Merged(n);
            n.SpriteId = ButtonSprite(n, "idle");
            var b = n.Button;
            b.Normal = Theme.S(n.SpriteId); b.Pressed = Theme.S(ButtonSprite(n, "pressed")); b.Disabled = Theme.S(ButtonSprite(n, "disabled"));
            if (n.Img != null) n.Img.sprite = b.Interactable ? b.Normal : b.Disabled;
            string size = n.S("size", "L");
            var st = Theme.Type(n.S("style", Theme.Str("button." + size + ".style", "button_l")), ctx.Compact);
            st.Color = Theme.C(Theme.Str("button.variants." + variant + ".label_color", "white"));
            string stroke = Theme.Str("button.variants." + variant + ".stroke");
            if (stroke != null) { if (st.StrokeW <= 0) st.StrokeW = 2; st.StrokeColor = Theme.C(stroke); } else st.StrokeW = 0;
            b.LabelStyle = st;
            if (n.Label != null) TextKit.Apply(n.Label.Text, st);
            Relayout();
        }

        public UiButton Btn(string id) { var n = this[id]; return n != null ? n.Button : null; }
        public RectTransform Rt(string id) { var n = this[id]; return n != null ? n.Rt : null; }
        public Rect RectOf(string id) { Rect r; return rects.TryGetValue(id, out r) ? r : new Rect(); }

        /// <summary>Clear the runtime patches of one element (back to the authored layout).</summary>
        public void Unpatch(string id) { patches.Remove(id); }
    }

    /// <summary>Text set like screens2 renders it: Nunito by weight, size and line pitch from the type token, stroke as an
    /// outward outline in the enamel's ink, the optical box (baseline to cap height, x-height aware) centred vertically and
    /// the ink box centred horizontally.</summary>
    public static class TextKit
    {
        static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();

        public static TextMeshProUGUI Make(RectTransform rt, Theme.Style st)
        {
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.raycastTarget = false;
            t.richText = true;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.margin = Vector4.zero;
            Apply(t, st);
            return t;
        }

        public static void Apply(TextMeshProUGUI t, Theme.Style st)
        {
            var font = Theme.Font(st.Weight);
            t.font = font;
            t.fontSize = st.Size;
            t.color = st.Color;
            t.characterSpacing = st.Tracking / Mathf.Max(1f, st.Size) * 100f;
            if (font != null)
            {
                float lh = font.faceInfo.lineHeight * st.Size / font.faceInfo.pointSize;
                t.lineSpacing = (st.Line - lh) / st.Size * 100f;
                t.fontSharedMaterial = Mat(font, st.StrokeW, st.StrokeColor, st.Size);
            }
        }

        /// <summary>SDF material with an outward stroke of <paramref name="w"/> pt at font size <paramref name="size"/>: outline
        /// width and face dilate both t / GradientScale (t = stroke in atlas px), so the face keeps its weight and the stroke
        /// grows outward like PIL's stroke_width.</summary>
        public static Material Mat(TMP_FontAsset font, float w, Color c, float size)
        {
            if (w <= 0f) return font.material;
            string key = font.name + "|" + w.ToString("0.##", CultureInfo.InvariantCulture) + "|" + ColorUtility.ToHtmlStringRGBA(c) + "|" + size.ToString("0.#", CultureInfo.InvariantCulture);
            Material m;
            if (mats.TryGetValue(key, out m)) return m;
            m = new Material(font.material) { name = key };
            float gs = m.HasProperty(ShaderUtilities.ID_GradientScale) ? m.GetFloat(ShaderUtilities.ID_GradientScale) : 10f;
            if (StrokeAsShadow)
            {
                // owner review (2026-12-01): white labels on enamel get a soft 1.5 pt drop shadow in the enamel's ink, no outline
                float dpx = 1.5f * font.faceInfo.pointSize / size;
                m.EnableKeyword(ShaderUtilities.Keyword_Underlay);
                m.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(c.r, c.g, c.b, 0.75f));
                m.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0f);
                m.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -Mathf.Clamp(dpx / gs, 0f, 1f));
                m.SetFloat(ShaderUtilities.ID_UnderlayDilate, 0.1f);
                m.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0.35f);
                m.SetFloat(ShaderUtilities.ID_ScaleRatio_C, 1f);
                mats[key] = m;
                return m;
            }
            float tpx = w * font.faceInfo.pointSize / size;
            float ow = Mathf.Clamp(tpx / gs * OutlineGain, 0f, 1f);
            m.EnableKeyword(ShaderUtilities.Keyword_Outline);
            m.SetColor(ShaderUtilities.ID_OutlineColor, c);
            m.SetFloat(ShaderUtilities.ID_OutlineWidth, ow);
            m.SetFloat(ShaderUtilities.ID_FaceDilate, ow);
            m.SetFloat(ShaderUtilities.ID_ScaleRatio_A, 1f);
            mats[key] = m;
            return m;
        }

        public static float OutlineGain = 1f;
        /// <summary>Text strokes (tokens: white on enamel) are drawn as a soft drop shadow in the stroke colour instead.</summary>
        public static bool StrokeAsShadow = true;

        public static float Width(string text, Theme.Style st)
        {
            var font = Theme.Font(st.Weight);
            if (font == null || string.IsNullOrEmpty(text)) return 0f;
            float s = st.Size / font.faceInfo.pointSize, w = 0f;
            int n = 0;
            foreach (char ch in text)
            {
                TMP_Character c;
                if (font.characterLookupTable.TryGetValue(ch, out c)) w += c.glyph.metrics.horizontalAdvance * s;
                n++;
            }
            return w + st.Tracking * Mathf.Max(0, n - 1);
        }

        static int CountLines(string s)
        {
            int n = 1;
            foreach (char c in s) if (c == '\n') n++;
            return n;
        }

        static string Plain(string s) { return System.Text.RegularExpressions.Regex.Replace(s ?? "", "<[^>]+>", ""); }

        /// <summary>Optical box height above the baseline (render.py optical_height): cap height for caps / digits, moving
        /// toward the x-height with the share of lowercase letters without ascenders.</summary>
        public static float OpticalHeight(string line, float cap, float x)
        {
            const string upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789$¢%#&?!", asc = "bdfhklt";
            int letters = 0, tall = 0;
            bool lower = false;
            foreach (char c in line)
            {
                if (char.IsWhiteSpace(c)) continue;
                letters++;
                if (char.IsLower(c)) lower = true;
                if (upper.IndexOf(c) >= 0 || asc.IndexOf(c) >= 0) tall++;
            }
            if (letters == 0 || !lower) return cap;
            return x + (cap - x) * tall / letters;
        }

        /// <summary>Place a text node: box is in frame pt; the node's RectTransform is positioned relative to its Unity parent.</summary>
        public static void Layout(LNode n, Rect box)
        {
            var t = n.Text;
            if (t == null) return;
            var font = t.font;
            if (font == null) return;
            var rt = n.Rt;
            var parentRect = ParentRect(n);
            string align = n.S("align", "center"), valign = n.S("valign", "center");
            if (n.Has("wrap") && (bool)n.E["wrap"])
            {
                // a wrapped block: top-aligned in its box
                t.textWrappingMode = TextWrappingModes.Normal;
                rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
                rt.pivot = new Vector2(0, 1);
                rt.sizeDelta = new Vector2(box.width, box.height);
                rt.anchoredPosition = new Vector2(box.x - parentRect.x, -(box.y - parentRect.y));
                t.alignment = align == "left" ? TextAlignmentOptions.TopLeft : align == "right" ? TextAlignmentOptions.TopRight : TextAlignmentOptions.Top;
                return;
            }
            float size = t.fontSize, s = size / font.faceInfo.pointSize;
            float cap = font.faceInfo.capLine * s, xh = font.faceInfo.meanLine * s, asc = font.faceInfo.ascentLine * s;
            string text = Plain(t.text);
            var lines = text.Split('\n');
            float lineH = font.faceInfo.lineHeight * s + t.lineSpacing * 0.01f * size;
            float oh0 = OpticalHeight(lines[0], cap, xh);
            float base0;
            if (valign == "baseline") base0 = box.y + n.F("baseline", box.height * 0.75f);
            else if (valign == "top") base0 = box.y + (lineH + cap) / 2f;
            else
            {
                float block = (lines.Length - 1) * lineH + oh0;
                base0 = box.y + (box.height - block) / 2f + oh0;
            }
            float sw = 0f;
            var st = t.fontSharedMaterial;
            float width = Mathf.Max(box.width, 1f) + 400f;
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
            rt.sizeDelta = new Vector2(width, lineH * lines.Length + 4f);
            t.alignment = align == "left" ? TextAlignmentOptions.TopLeft : align == "right" ? TextAlignmentOptions.TopRight : TextAlignmentOptions.Top;
            float top = base0 - asc;
            float cx;
            if (align == "left") { rt.pivot = new Vector2(0, 1); cx = box.x + sw; }
            else if (align == "right") { rt.pivot = new Vector2(1, 1); cx = box.xMax - sw; }
            else { rt.pivot = new Vector2(.5f, 1); cx = box.center.x; }
            rt.anchoredPosition = new Vector2(cx - parentRect.x, -(top - parentRect.y));
            n.OpticalDx = 0f;
            if (align == "center" && lines.Length == 1 && text.Length > 0 && rt.gameObject.activeInHierarchy)
            {
                t.ForceMeshUpdate();
                var ti = t.textInfo;
                float mn = float.MaxValue, mx = float.MinValue;
                for (int i = 0; i < ti.characterCount; i++)
                {
                    var ci = ti.characterInfo[i];
                    if (!ci.isVisible) continue;
                    mn = Mathf.Min(mn, ci.bottomLeft.x);
                    mx = Mathf.Max(mx, ci.topRight.x);
                }
                if (mn < mx)
                {
                    // local x of the ink centre relative to the pivot (pivot x = 0.5 of the rect)
                    float inkC = (mn + mx) / 2f;
                    n.OpticalDx = -inkC;
                    rt.anchoredPosition += new Vector2(-inkC, 0);
                }
            }
        }

        static Rect ParentRect(LNode n)
        {
            // the Unity parent of a text node is its layout parent's transform when built in the tree; positions are relative
            // to that parent's rect (top-left)
            var p = n.Rt.parent as RectTransform;
            for (var q = n.Parent; q != null; q = q.Parent) if (q.Rt == p) return q.R;
            if (n.Parent != null && n.Parent.Rt == p) return n.Parent.R;
            return LayoutRoots.RectOf(p);
        }
    }

    /// <summary>Resolved rects of transforms that are not layout nodes (view roots: the whole frame).</summary>
    public static class LayoutRoots
    {
        public static readonly Dictionary<Transform, Rect> Map = new Dictionary<Transform, Rect>();
        public static Rect RectOf(Transform t) { Rect r; return t != null && Map.TryGetValue(t, out r) ? r : new Rect(); }
    }
}
