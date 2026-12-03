using System;
using System.Collections.Generic;
using System.Globalization;
using CoinChain.Core;
using TMPro;
using UnityEngine;

namespace CoinChain.Game
{
    /// <summary>
    /// The look, as data: Resources/CoinChainUI/ui.json (sprite manifest written by Tools/import-art.py: atlas page, packed
    /// rect, body, 9-slice border, label face, fixed slice scale, engine shadows, backgrounds, room placements, map tiles, coin
    /// animations), tokens.json (colours, type styles, elevation, components, motion) and layout/*.json (one declarative
    /// layout per screen, built by <see cref="Layout"/>). Nothing visual is hand-coded here: re-running the importer and
    /// rebuilding restyles the game. Units: pt (1 pt = 3 px at the 3x reference), y down.
    /// </summary>
    public static class Theme
    {
        public const float Scale = 3f;                       // px per pt of the art (tokens.scale)
        const string Dir = "CoinChainUI/";

        public sealed class Info
        {
            public string Id, Kind, Of, Elev;
            public int Page, Pad;
            public RectInt Rect;                             // packed rect in the page, y down
            public int[] Body, Border, Face;                 // relative to the packed rect (px)
            public float K, Ds = 1f, DesignAspect, LayoutFacePt;
            public bool IsNine => Kind == "nine";
            public float BodyW => Body[2] - Body[0];
            public float BodyH => Body[3] - Body[1];
            public float Aspect => BodyW / Mathf.Max(1f, BodyH);
            /// <summary>Aspect the layouts were measured with (the registry sprite this one replaced), else its own.</summary>
            public float LayoutAspect => DesignAspect > 0f ? DesignAspect : Aspect;
        }

        public sealed class Bg
        {
            public string Id; public int W, H; public float CropTop; public float[] Path; public string[] Busy;
            /// <summary>Mean busyness (0 plain .. 9 busy) of the art inside a rect given in art fractions (0..1).</summary>
            public float BusyIn(float x0, float y0, float x1, float y1)
            {
                if (Busy == null || Busy.Length == 0) return 0f;
                int rows = Busy.Length, cols = Busy[0].Length;
                int c0 = Mathf.Clamp(Mathf.FloorToInt(x0 * cols), 0, cols - 1), c1 = Mathf.Clamp(Mathf.CeilToInt(x1 * cols) - 1, 0, cols - 1);
                int r0 = Mathf.Clamp(Mathf.FloorToInt(y0 * rows), 0, rows - 1), r1 = Mathf.Clamp(Mathf.CeilToInt(y1 * rows) - 1, 0, rows - 1);
                float sum = 0f; int n = 0;
                for (int r = r0; r <= r1; r++) for (int c = c0; c <= c1; c++) { sum += Busy[r][c] - '0'; n++; }
                return n > 0 ? sum / n : 0f;
            }
        }
        public sealed class Style
        {
            public string Name; public float Size, Line, Tracking; public int Weight; public Color Color; public float StrokeW; public Color StrokeColor;
            public Style Clone() { return (Style)MemberwiseClone(); }
        }
        public sealed class Elevation { public float Dx, Dy, Blur, Opacity; public Color Color; }
        public sealed class PlacePart { public string Sprite; public float Nx, Ny, Nw, Nh; }
        public sealed class Place { public int Room; public string Bg; public float Zoom = 1f; public Dictionary<string, List<PlacePart>> Items = new Dictionary<string, List<PlacePart>>(); }
        public sealed class Anim { public string[] Frames; public float[] Ms; public float CanvasCells; public bool Loop; }

        static readonly Dictionary<string, Info> infos = new Dictionary<string, Info>();
        static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>(), canvases = new Dictionary<string, Sprite>();
        static readonly Dictionary<string, Bg> bgs = new Dictionary<string, Bg>();
        static readonly Dictionary<string, Texture2D> bgTex = new Dictionary<string, Texture2D>();
        static readonly Dictionary<string, Color> colors = new Dictionary<string, Color>();
        static readonly Dictionary<string, Elevation> elevations = new Dictionary<string, Elevation>();
        static readonly Dictionary<string, Anim> anims = new Dictionary<string, Anim>();
        static readonly Dictionary<int, float> diameters = new Dictionary<int, float>();
        static readonly Dictionary<int, TMP_FontAsset> fonts = new Dictionary<int, TMP_FontAsset>();
        public static readonly List<Place> Places = new List<Place>();
        public static string[] MapTiles = new string[0];
        public static float MapSpacing = 0.12f, MapZigzag = 0.075f;
        public static Dictionary<string, object> Tokens;
        static Texture2D[] pages;
        static bool loaded;

        // ------------------------------------------------------------------ load

        public static void Load()
        {
            if (loaded) return;
            loaded = true;
            var t = Resources.Load<TextAsset>(Dir + "tokens");
            Tokens = t != null ? (Dictionary<string, object>)MiniJson.Parse(t.text) : new Dictionary<string, object>();
            if (t == null) Debug.LogError("CoinChain: tokens.json missing - run python Tools/import-art.py");
            foreach (var kv in Obj(Tokens, "colors")) colors[kv.Key] = Hex((string)kv.Value);
            foreach (var kv in Obj(Tokens, "elevation"))
            {
                var e = kv.Value as Dictionary<string, object>;
                if (e == null) continue;
                elevations[kv.Key] = new Elevation
                {
                    Dx = F(e, "dx"), Dy = F(e, "dy"), Blur = F(e, "blur"), Opacity = F(e, "opacity"),
                    Color = C((string)e["color"]),
                };
            }
            var m = Resources.Load<TextAsset>(Dir + "ui");
            if (m == null) { Debug.LogError("CoinChain: ui.json missing - run python Tools/import-art.py"); return; }
            var man = (Dictionary<string, object>)MiniJson.Parse(m.text);
            var pl = (List<object>)man["pages"];
            pages = new Texture2D[pl.Count];
            for (int i = 0; i < pl.Count; i++)
            {
                pages[i] = Resources.Load<Texture2D>(Dir + (string)pl[i]);
                if (pages[i] == null) Debug.LogError("CoinChain: atlas page missing " + pl[i]);
            }
            foreach (var kv in Obj(man, "sprites"))
            {
                var d = (Dictionary<string, object>)kv.Value;
                var r = Ints(d["rect"]);
                var info = new Info
                {
                    Id = kv.Key, Kind = (string)d["kind"], Page = (int)Convert.ToDouble(d["page"], CultureInfo.InvariantCulture),
                    Rect = new RectInt(r[0], r[1], r[2], r[3]), Body = Ints(d["body"]),
                    Border = d.ContainsKey("border") ? Ints(d["border"]) : null, Face = d.ContainsKey("face") ? Ints(d["face"]) : new[] { 0, 0, 0, 0 },
                    K = d.ContainsKey("k") ? F(d, "k") : 0f, Pad = d.ContainsKey("pad") ? (int)F(d, "pad") : 0, Ds = d.ContainsKey("ds") ? F(d, "ds") : 1f,
                    Of = d.ContainsKey("of") ? (string)d["of"] : null, DesignAspect = d.ContainsKey("dasp") ? F(d, "dasp") : 0f, LayoutFacePt = d.ContainsKey("lface") ? F(d, "lface") : 0f, Elev = d.ContainsKey("elev") ? (string)d["elev"] : null,
                };
                infos[kv.Key] = info;
            }
            foreach (var kv in Obj(man, "backgrounds"))
            {
                var d = (Dictionary<string, object>)kv.Value;
                var b = new Bg { Id = kv.Key, W = (int)F(d, "w"), H = (int)F(d, "h"), CropTop = F(d, "crop_top") };
                if (d.ContainsKey("path")) { var l = (List<object>)d["path"]; b.Path = new float[l.Count]; for (int i = 0; i < l.Count; i++) b.Path[i] = Convert.ToSingle(l[i], CultureInfo.InvariantCulture); }
                if (d.ContainsKey("busy")) { var l = (List<object>)d["busy"]; b.Busy = new string[l.Count]; for (int i = 0; i < l.Count; i++) b.Busy[i] = (string)l[i]; }
                bgs[kv.Key] = b;
            }
            foreach (var o in (List<object>)man["places"])
            {
                var d = (Dictionary<string, object>)o;
                var p = new Place { Room = (int)F(d, "room"), Bg = (string)d["bg"], Zoom = d.ContainsKey("zoom") ? F(d, "zoom") : 1f };
                foreach (var kv in Obj(d, "items"))
                {
                    if (kv.Value == null) { p.Items[kv.Key] = null; continue; }
                    var parts = new List<PlacePart>();
                    foreach (var q in (List<object>)kv.Value)
                    {
                        var e = (Dictionary<string, object>)q;
                        parts.Add(new PlacePart { Sprite = (string)e["sprite"], Nx = F(e, "nx"), Ny = F(e, "ny"), Nw = F(e, "nw"), Nh = F(e, "nh") });
                    }
                    p.Items[kv.Key] = parts;
                }
                Places.Add(p);
            }
            var map = Obj(man, "map");
            if (map.ContainsKey("tiles")) { var l = (List<object>)map["tiles"]; MapTiles = new string[l.Count]; for (int i = 0; i < l.Count; i++) MapTiles[i] = (string)l[i]; }
            if (map.ContainsKey("spacing")) MapSpacing = F(map, "spacing");
            if (map.ContainsKey("zigzag")) MapZigzag = F(map, "zigzag");
            var coins = Obj(man, "coins");
            foreach (var kv in Obj(coins, "diameter")) diameters[int.Parse(kv.Key)] = Convert.ToSingle(kv.Value, CultureInfo.InvariantCulture);
            foreach (var kv in Obj(coins, "anims"))
            {
                var d = (Dictionary<string, object>)kv.Value;
                var fl = (List<object>)d["frames"]; var ml = (List<object>)d["ms"];
                var a = new Anim { Frames = new string[fl.Count], Ms = new float[ml.Count], CanvasCells = F(d, "canvas_cells"), Loop = d.ContainsKey("loop") && (bool)d["loop"] };
                for (int i = 0; i < fl.Count; i++) a.Frames[i] = (string)fl[i];
                for (int i = 0; i < ml.Count; i++) a.Ms[i] = Convert.ToSingle(ml[i], CultureInfo.InvariantCulture);
                anims[kv.Key] = a;
            }
            fonts[700] = Resources.Load<TMP_FontAsset>("CoinChainFonts/Nunito-Bold SDF");
            fonts[800] = Resources.Load<TMP_FontAsset>("CoinChainFonts/Nunito-ExtraBold SDF");
            fonts[900] = Resources.Load<TMP_FontAsset>("CoinChainFonts/Nunito-Black SDF");
            if (fonts[900] == null) Debug.LogError("CoinChain: Nunito font assets missing (build with -rebuildFonts)");
        }

        // ------------------------------------------------------------------ sprites

        public static bool Has(string id) { return id != null && infos.ContainsKey(id); }
        public static Info I(string id) { Info i; return id != null && infos.TryGetValue(id, out i) ? i : null; }

        /// <summary>The sprite's body (the opaque box a layout rect means), with its 9-slice border relative to the body.</summary>
        public static Sprite S(string id)
        {
            if (id == null) return null;
            Sprite s;
            if (sprites.TryGetValue(id, out s)) return s;
            var i = I(id);
            if (i == null || pages == null || pages[i.Page] == null) { if (i == null && !id.StartsWith("wish_") && !id.StartsWith("bg_")) Debug.LogWarning("CoinChain: sprite missing " + id); sprites[id] = null; return null; }
            var tex = pages[i.Page];
            float x = i.Rect.x + i.Body[0], yTop = i.Rect.y + i.Body[1], w = i.BodyW, h = i.BodyH;
            var r = new Rect(x, tex.height - yTop - h, w, h);
            Vector4 border = Vector4.zero;
            if (i.Border != null)
            {
                float l = Mathf.Max(0, i.Border[0] - i.Body[0]), t = Mathf.Max(0, i.Border[1] - i.Body[1]);
                float rr = Mathf.Max(0, i.Border[2] - (i.Rect.width - i.Body[2])), b = Mathf.Max(0, i.Border[3] - (i.Rect.height - i.Body[3]));
                border = new Vector4(Mathf.Min(l, w - 1), Mathf.Min(b, h - 1), Mathf.Min(rr, w - 1), Mathf.Min(t, h - 1));
            }
            s = Sprite.Create(tex, r, new Vector2(0.5f, 0.5f), 100f * Scale, 0, SpriteMeshType.FullRect, border);
            s.name = id;
            sprites[id] = s;
            return s;
        }

        /// <summary>The whole packed canvas (coins: canvas = one cell; animation frames: 1.25 cells).</summary>
        public static Sprite Canvas(string id)
        {
            Sprite s;
            if (canvases.TryGetValue(id, out s)) return s;
            var i = I(id);
            if (i == null || pages == null) return null;
            var tex = pages[i.Page];
            s = Sprite.Create(tex, new Rect(i.Rect.x, tex.height - i.Rect.y - i.Rect.height, i.Rect.width, i.Rect.height), new Vector2(0.5f, 0.5f), 100f * Scale, 0, SpriteMeshType.FullRect);
            s.name = id;
            canvases[id] = s;
            return s;
        }

        /// <summary>Label face inside a sprite rect drawn at pt-per-px <paramref name="s"/> (render.py face_rect).</summary>
        public static Rect Face(string id, Rect rect, float ptPerPx)
        {
            var i = I(id);
            if (i == null) return rect;
            if (i.LayoutFacePt > 0f) { float q = i.LayoutFacePt; return new Rect(rect.x + q, rect.y + q, rect.width - 2 * q, rect.height - 2 * q); }
            var f = i.Face;
            return new Rect(rect.x + f[0] * ptPerPx, rect.y + f[1] * ptPerPx, rect.width - (f[0] + f[2]) * ptPerPx, rect.height - (f[1] + f[3]) * ptPerPx);
        }

        public static Anim A(string id) { Anim a; return anims.TryGetValue(id, out a) ? a : null; }
        public static float CoinDiameter(int value) { float d; return diameters.TryGetValue(value, out d) ? d : 0.8f; }
        public static string CoinKey(int v) { return v == 1 ? "01" : v == 5 ? "05" : v == 10 ? "10" : "25"; }
        public static string CoinId(int v) { return "coin_" + CoinKey(v); }

        // ------------------------------------------------------------------ backgrounds (JPEG bytes, decoded on first use)

        public static Bg B(string id) { Bg b; return id != null && bgs.TryGetValue(id, out b) ? b : null; }

        public static Texture2D Background(string id)
        {
            Texture2D t;
            if (bgTex.TryGetValue(id, out t) && t != null) return t;
            var ta = Resources.Load<TextAsset>(Dir + id);
            if (ta == null) return null;
            t = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = id, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            t.LoadImage(ta.bytes, true);
            Resources.UnloadAsset(ta);
            bgTex[id] = t;
            return t;
        }

        /// <summary>Free decoded backgrounds not in <paramref name="keep"/> (GPU memory on phones).</summary>
        public static void TrimBackgrounds(ICollection<string> keep)
        {
            var drop = new List<string>();
            foreach (var kv in bgTex) if (!keep.Contains(kv.Key)) drop.Add(kv.Key);
            foreach (var k in drop) { UnityEngine.Object.Destroy(bgTex[k]); bgTex.Remove(k); }
        }

        // ------------------------------------------------------------------ tokens

        public static Color C(string token)
        {
            Color c;
            if (token != null && colors.TryGetValue(token, out c)) return c;
            return token != null && token.StartsWith("#") ? Hex(token) : Color.magenta;
        }

        public static Color C(string token, float alpha) { var c = C(token); c.a = alpha; return c; }

        public static Elevation E(string name) { Elevation e; return name != null && elevations.TryGetValue(name, out e) ? e : null; }

        public static Style Type(string name, bool compact)
        {
            var types = Obj(Tokens, "type");
            if (!types.ContainsKey(name)) name = "body";
            var d = (Dictionary<string, object>)types[name];
            var st = new Style { Name = name, Size = F(d, "size"), Line = F(d, "line"), Tracking = F(d, "tracking") };
            if (compact && d.ContainsKey("compact")) { var c = (Dictionary<string, object>)d["compact"]; if (c.ContainsKey("size")) st.Size = F(c, "size"); if (c.ContainsKey("line")) st.Line = F(c, "line"); }
            string w = Convert.ToString(d["weight"], CultureInfo.InvariantCulture);
            st.Weight = w == "heavy" ? 900 : w == "bold" ? 800 : int.Parse(w);
            st.Color = C((string)d["color"]);
            if (d.ContainsKey("stroke") && d["stroke"] is Dictionary<string, object> s) { st.StrokeW = F(s, "w"); st.StrokeColor = C((string)s["color"]); }
            return st;
        }

        public static float Num(string path, float fallback = 0f)
        {
            object o = Tokens;
            foreach (var part in path.Split('.'))
            {
                var d = o as Dictionary<string, object>;
                if (d == null || !d.ContainsKey(part)) return fallback;
                o = d[part];
            }
            try { return Convert.ToSingle(o, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        public static string Str(string path, string fallback = null)
        {
            object o = Tokens;
            foreach (var part in path.Split('.'))
            {
                var d = o as Dictionary<string, object>;
                if (d == null || !d.ContainsKey(part)) return fallback;
                o = d[part];
            }
            return o as string ?? fallback;
        }

        public static TMP_FontAsset Font(int weight)
        {
            int w = weight >= 850 ? 900 : weight >= 750 ? 800 : 700;
            TMP_FontAsset f;
            return fonts.TryGetValue(w, out f) && f != null ? f : fonts[900];
        }

        // ------------------------------------------------------------------ helpers

        public static Dictionary<string, object> Obj(Dictionary<string, object> d, string key)
        {
            object o;
            return d != null && d.TryGetValue(key, out o) && o is Dictionary<string, object> r ? r : new Dictionary<string, object>();
        }

        public static float F(Dictionary<string, object> d, string key, float fallback = 0f)
        {
            object o;
            if (d == null || !d.TryGetValue(key, out o) || o == null) return fallback;
            try { return Convert.ToSingle(o, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        static int[] Ints(object o)
        {
            var l = (List<object>)o;
            var r = new int[l.Count];
            for (int i = 0; i < l.Count; i++) r[i] = (int)Math.Round(Convert.ToDouble(l[i], CultureInfo.InvariantCulture));
            return r;
        }

        public static Color Hex(string h) { Color c; ColorUtility.TryParseHtmlString(h, out c); return c; }
    }

    /// <summary>Colour roles by name (tokens.json); kept as a class so call sites read like the spec.</summary>
    public static class Pal
    {
        public static Color Ink => Theme.C("ink");
        public static Color Muted => Theme.C("ink_muted");
        public static Color Navy => Theme.C("navy");
        public static Color Sky => Theme.C("sky");
        public static Color SkyLight => Theme.C("sky_light");
        public static Color Paper => Theme.C("paper");
        public static Color Green => Theme.C("green");
        public static Color GreenInk => Theme.C("green_ink");
        public static Color Coral => Theme.C("coral");
        public static Color Stamp => Theme.C("stamp");
        public static Color Gold => Theme.C("gold");
        public static Color White => Color.white;
        public static Color A(Color c, float a) { c.a = a; return c; }
    }
}
