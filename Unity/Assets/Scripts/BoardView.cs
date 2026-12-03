using System;
using System.Collections;
using System.Collections.Generic;
using CoinChain.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace CoinChain.Game
{
    /// <summary>
    /// The board as screens2 draws it (README "Board, selection and text centring"): tile_light / tile_blue checker at
    /// cell = (board width - 28) / columns (at most 60 pt), gap pieces for holes, IOU slips under coins (94% of a cell),
    /// boxes over them (92%), coins as the blend stills on a soft round shadow, and the 9-slice frame on top.
    /// Selection: nothing joins the coins; selected coins lift (x1.08, finger x1.10, 2 pt up, lifted shadow) over one
    /// connected region (cells inset 1.5 pt, bridged, rounded, one stencil value) in select / valid / over colours with a
    /// 2 pt rim; the sum sumTag sits 12 pt above the finger cell and shows the running sum, then the coin it will make.
    /// Merges: absorbed coins spin (hybrid strip) and slide into the last cell, which flips into the new coin (hybrid flip,
    /// frame 12 = the still). Rules live only in CoinChain.Core. Board-local coordinates: pt, y down from the frame's
    /// top-left (cells start at frame_pt).
    /// </summary>
    public sealed class BoardView : MonoBehaviour
    {
        const float HitRadius = 0.40f;   // x cell: 80% of the cell

        sealed class CoinView
        {
            public RectTransform Rt;
            public CanvasGroup Cg;
            public Image Shadow, Coin, Crate, CrateShadow, Ring;
            public int Value, Cell;
            public bool Selected, Animating, Hidden, Ghost;
            public Image SelRing;
            public float Lift, Pop = 1f, Shake, Flash, AnimScale = 1f;
            public string AnimId;          // flip / spin frames playing on this coin
            public float AnimT;
            public bool AnimLoop;
        }

        GameApp app;
        GameState S => app.State;
        int cols = 6, rows = 7;
        float cell = 57.67f, fp = 14f;
        Rect boardRect;                            // frame pt
        RectTransform root, inner, tileLayer, markLayer, regionLayer, coinLayer, chainLayer, ghostLayer, fx, overlay;
        Image frameImg;
        public RectTransform Root => root;
        CoinView[] views = new CoinView[42];
        readonly List<CoinView> pool = new List<CoinView>();
        readonly List<Image> tileImgs = new List<Image>();
        readonly Dictionary<int, Image> slips = new Dictionary<int, Image>();

        // chain state
        readonly List<int> chain = new List<int>();
        bool dragging;
        int fingerId = -1;
        Vector2 lastLocal;
        float chainStart, capFeedbackAt = -10f;
        bool offBoard;
        public bool Busy { get; private set; }
        public bool DemoDriving;
        int hotCell = -1;
        bool showHot;

        // selection region: fills then edges, one stencil value (every pixel drawn once)
        readonly List<Image> regionFills = new List<Image>(), regionEdges = new List<Image>();
        Material regionMat;
        CanvasGroup regionGroup;
        public int SoftCancels, OffBoardCancels, CrateSlides, FlipMerges, LandedBars, SpinAbsorbs;
        SumTag sumTag;
        float tagShake;

        public void Build(GameApp owner, RectTransform boardNode, RectTransform fxLayer, RectTransform coachOverlay)
        {
            app = owner;
            fx = fxLayer;
            overlay = coachOverlay;
            root = boardNode;
            inner = Ui.Rect("Inner", root);
            inner.anchorMin = inner.anchorMax = new Vector2(0, 1);
            inner.pivot = new Vector2(0, 1);
            tileLayer = Full("Tiles");
            markLayer = Full("Slips");
            regionLayer = Full("SelectRegion");
            regionGroup = Ui.Group(regionLayer.gameObject);
            regionGroup.blocksRaycasts = false;
            coinLayer = Full("Coins");
            chainLayer = Full("ChainCoins");
            frameImg = Ui.Image("Frame", inner, Theme.S("board_frame"));
            frameImg.type = Image.Type.Sliced;
            frameImg.fillCenter = false;
            ghostLayer = Full("Ghost");
            // the stencil buffer is not reliably cleared before the overlay canvas draws (WebGL): reset it under the board
            var clear = Ui.Image("StencilClear", regionLayer, Art.White);
            clear.material = StencilClearMat();
            Ui.Stretch(clear.rectTransform);
            regionMat = StencilMat(1);
            sumTag = new SumTag(fx);
        }

        RectTransform Full(string name)
        {
            var r = Ui.Rect(name, inner);
            Ui.Stretch(r);
            return r;
        }

        public static Material StencilClearMat()
        {
            var m = new Material(Shader.Find("UI/Default"));
            m.SetFloat("_Stencil", 0);
            m.SetFloat("_StencilComp", (float)CompareFunction.Always);
            m.SetFloat("_StencilOp", (float)StencilOp.Replace);
            m.SetFloat("_StencilReadMask", 255);
            m.SetFloat("_StencilWriteMask", 255);
            m.SetFloat("_ColorMask", 0);
            return m;
        }

        /// <summary>Draw only where the stencil is not yet <paramref name="refId"/> and mark it (one even opacity per shape).</summary>
        public static Material StencilMat(int refId, bool colorWrite = true)
        {
            var m = new Material(Shader.Find("UI/Default"));
            m.SetFloat("_Stencil", refId);
            m.SetFloat("_StencilComp", (float)CompareFunction.NotEqual);
            m.SetFloat("_StencilOp", (float)StencilOp.Replace);
            m.SetFloat("_StencilReadMask", 255);
            m.SetFloat("_StencilWriteMask", 255);
            m.SetFloat("_ColorMask", colorWrite ? 15 : 0);
            m.EnableKeyword("UNITY_UI_ALPHACLIP");
            return m;
        }

        // ------------------------------------------------------------------ geometry

        /// <summary>The board rect for a cols x rows level inside the layout's board slot: cell = min(60, (w - 28) / cols),
        /// centred on the slot (the slot is centred between the HUD and the bottom bar).</summary>
        public static Rect Fit(Rect slot, Rect band, int cols, int rows)
        {
            float fpt = Theme.Num("components.board.frame_pt", 14f), cmax = Theme.Num("components.board.cell_max", 60f);
            float c = Mathf.Min(cmax, (slot.width - 2 * fpt) / cols);
            float maxH = band.height - 8f;
            if (rows * c + 2 * fpt > maxH) c = (maxH - 2 * fpt) / rows;
            float w = cols * c + 2 * fpt, h = rows * c + 2 * fpt;
            return new Rect(slot.center.x - w / 2f, band.center.y - h / 2f, w, h);
        }

        /// <summary>Set the board up for a run: size (frame pt rect from <see cref="Fit"/>), tiles, gaps, IOU slips.</summary>
        public void Configure(Rect rect, ulong initialTiles)
        {
            int w = S.Topo.Width, h = S.Topo.Height;
            for (int i = 0; i < views.Length; i++) { Recycle(views[i]); views[i] = null; }
            cols = w; rows = h;
            views = new CoinView[w * h];
            fp = Theme.Num("components.board.frame_pt", 14f);
            boardRect = rect;
            cell = (rect.width - 2 * fp) / cols;
            Ui.Place(inner, 0, 0, rect.width, rect.height);
            // frame: k = cell px / 172 (README), drawn over the tiles, centre off
            var fi = Theme.I("board_frame");
            if (fi != null)
            {
                float k = cell * Theme.Scale / 172f;
                frameImg.pixelsPerUnitMultiplier = 1f / k;
                Ui.Place(frameImg.rectTransform, 0, 0, rect.width, rect.height);
            }
            foreach (var t in tileImgs) if (t != null) Destroy(t.gameObject);
            tileImgs.Clear();
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int i = r * cols + c;
                    Vector2 p = CellCentre(i);
                    Image t;
                    if (S.Topo.IsHole(i))
                    {
                        // round 5: a permanent hole is a notch in the board: no tile (the desk shows through), and each
                        // neighbouring tile's edge casts a soft shadow into it, as if the board stood above the desk
                        float cs = cell + 0.5f;
                        t = Ui.Image("Gap", tileLayer, Art.White, new Color(1, 1, 1, 0));
                        Ui.PlaceCentre(t.rectTransform, p.x, p.y, cs, cs);
                        bool up = r > 0 && !S.Topo.IsHole(i - cols), dn = r < rows - 1 && !S.Topo.IsHole(i + cols);
                        bool lf = c > 0 && !S.Topo.IsHole(i - 1), rt2 = c < cols - 1 && !S.Topo.IsHole(i + 1);
                        const float sh = 9f;
                        if (up) { var g = Ui.Image("ShadeTop", t.rectTransform, Art.GradientUp, Theme.C("navy", 0.42f)); Ui.PlaceCentre(g.rectTransform, cs / 2f, sh / 2f, cs, sh); g.rectTransform.localScale = new Vector3(1, -1, 1); }
                        if (dn) { var g = Ui.Image("ShadeBottom", t.rectTransform, Art.GradientUp, Theme.C("navy", 0.2f)); Ui.PlaceCentre(g.rectTransform, cs / 2f, cs - sh / 2f, cs, sh); }
                        if (lf) { var g = Ui.Image("ShadeLeft", t.rectTransform, Art.GradientUp, Theme.C("navy", 0.34f)); Ui.PlaceCentre(g.rectTransform, sh / 2f, cs / 2f, cs, sh); g.rectTransform.localEulerAngles = new Vector3(0, 0, -90f); }
                        if (rt2) { var g = Ui.Image("ShadeRight", t.rectTransform, Art.GradientUp, Theme.C("navy", 0.2f)); Ui.PlaceCentre(g.rectTransform, cs - sh / 2f, cs / 2f, cs, sh); g.rectTransform.localEulerAngles = new Vector3(0, 0, 90f); }
                    }
                    else
                    {
                        bool light = (r + c) % 2 == 0;
                        t = Ui.Image(light ? "TileLight" : "TileBlue", tileLayer, Theme.Canvas(light ? "tile_light" : "tile_blue"));
                        // owner review: a slightly deeper checker so silver coins hold (blue ~9% darker and a little more saturated,
                        // light a touch cooler); still a pale board
                        t.color = light ? new Color(0.975f, 0.985f, 1f) : new Color(0.86f, 0.9f, 0.97f);
                        Ui.PlaceCentre(t.rectTransform, p.x, p.y, cell + 0.5f, cell + 0.5f);
                    }
                    tileImgs.Add(t);
                }
            foreach (var s in slips.Values) if (s != null) Destroy(s.gameObject);
            slips.Clear();
            for (int i = 0; i < w * h; i++)
            {
                bool now = S.IsTile(i), was = ((initialTiles >> i) & 1UL) != 0;
                if (!now && !was) continue;
                var p = CellCentre(i);
                if (now)
                {
                    // round 4: the gen14 cream manila slip (no tint); the slip is 93% of its canvas, drawn at 0.98 of the cell
                    // so the navy corner lettering has room beside the coin
                    slips[i] = Ui.Image("IouSlip", markLayer, Theme.Canvas("iou"), Color.white);
                    float sc = cell * 0.98f / 0.93f;
                    Ui.PlaceCentre(slips[i].rectTransform, p.x, p.y, sc, sc);
                }
            }
        }

        /// <summary>IOU slip (until the gen13 art): a pale yellow paper square filling 92% of the cell with a 1 pt darker
        /// edge and a soft shadow, so a yellow border shows round the coin, and a small "IOU" tab in the top-left corner.</summary>
        Image Slip(int i, Vector2 p)
        {
            float s = cell * 0.92f;
            var root = Ui.Image("IouSlip", markLayer, Art.RoundRect, new Color(0.11f, 0.16f, 0.29f, 0.16f));
            root.type = Image.Type.Sliced;
            root.pixelsPerUnitMultiplier = 13f / 4f;
            Ui.PlaceCentre(root.rectTransform, p.x + 0.8f, p.y + 1.6f, s + 2f, s + 2f);
            var edge = Ui.Image("Edge", root.rectTransform, Art.RoundRect, Theme.Hex("#E0BE4A"));
            edge.type = Image.Type.Sliced; edge.pixelsPerUnitMultiplier = 13f / 4f;
            Ui.PlaceCentre(edge.rectTransform, (s + 2f) / 2f - 0.8f, (s + 2f) / 2f - 1.6f, s, s);
            var paper = Ui.Image("Paper", root.rectTransform, Art.RoundRect, Theme.Hex("#FFE89A"));
            paper.type = Image.Type.Sliced; paper.pixelsPerUnitMultiplier = 13f / 3f;
            Ui.PlaceCentre(paper.rectTransform, (s + 2f) / 2f - 0.8f, (s + 2f) / 2f - 1.6f, s - 2f, s - 2f);
            var tab = Ui.Rect("IouTab", root.rectTransform);
            float tw = cell * 0.36f, th = cell * 0.2f;
            Ui.Place(tab, 1.2f, 0.4f, tw, th);
            var st = Theme.Type("caption", false);
            st.Size = Mathf.Max(8f, th * 0.78f); st.Color = Theme.C("stamp"); st.Tracking = 0;
            var t = TextKit.Make(tab, st);
            t.text = "IOU";
            t.alignment = TextAlignmentOptions.Center;
            return root;
        }

        /// <summary>A sprite whose larger side is <paramref name="size"/> pt, centred at p (board pieces).</summary>
        Image SquareSprite(string name, Transform parent, string id, Vector2 p, float size)
        {
            var info = Theme.I(id);
            float a = info != null ? info.Aspect : 1f;
            float w = a >= 1 ? size : size * a, h = a >= 1 ? size / a : size;
            var img = Ui.Image(name, parent, Theme.S(id));
            Ui.PlaceCentre(img.rectTransform, p.x, p.y, w, h);
            return img;
        }

        public Vector2 CellCentre(int i) { int c = i % cols, r = i / cols; return new Vector2(fp + (c + 0.5f) * cell, fp + (r + 0.5f) * cell); }
        Vector2 CellCentre(int col, float row) { return new Vector2(fp + (col + 0.5f) * cell, fp + (row + 0.5f) * cell); }
        Vector2 Lifted(int i) { return CellCentre(i) - new Vector2(0, 2f); }
        static Vector2 U(Vector2 p) { return new Vector2(p.x, -p.y); }
        public float Cell => cell;
        public Rect BoardRect => boardRect;

        /// <summary>Board coords (pt) to frame coords (pt, y down).</summary>
        public Vector2 ToFrame(Vector2 b) { return new Vector2(boardRect.x + b.x, boardRect.y + b.y); }
        public Rect CellFrameRect(int i) { var c = CellCentre(i); return new Rect(boardRect.x + c.x - cell / 2f, boardRect.y + c.y - cell / 2f, cell, cell); }

        // ------------------------------------------------------------------ coin views

        CoinView NewView()
        {
            CoinView v;
            if (pool.Count > 0) { v = pool[pool.Count - 1]; pool.RemoveAt(pool.Count - 1); v.Rt.gameObject.SetActive(true); }
            else
            {
                v = new CoinView();
                v.Rt = Ui.Rect("Coin", coinLayer);
                v.Rt.anchorMin = v.Rt.anchorMax = new Vector2(0, 1);
                v.Rt.pivot = new Vector2(0.5f, 0.5f);
                v.Cg = Ui.Group(v.Rt.gameObject);
                v.Cg.blocksRaycasts = false;
                v.Cg.interactable = false;
                v.Shadow = Ui.Image("Shadow", v.Rt, Theme.Canvas("shadow_round"));
                v.Coin = Ui.Image("Face", v.Rt, null);
                v.SelRing = Ui.Image("SelRing", v.Rt, Theme.S("sel_ring"));
                v.Ring = Ui.Image("Shiny", v.Rt, Theme.S("ring_white"));
                v.CrateShadow = Ui.Image("BoxShadow", v.Rt, Theme.Canvas("shadow_square"));
                v.Crate = Ui.Image("Box", v.Rt, Theme.S("box"));
                foreach (var im in new[] { v.Shadow, v.Coin, v.SelRing, v.Ring, v.CrateShadow, v.Crate })
                {
                    var r = im.rectTransform;
                    r.anchorMin = r.anchorMax = new Vector2(.5f, .5f);
                    r.pivot = new Vector2(.5f, .5f);
                    im.raycastTarget = false;
                }
            }
            if (v.Rt.parent != coinLayer) v.Rt.SetParent(coinLayer, false);
            v.Selected = v.Animating = v.Hidden = v.Ghost = false;
            v.Lift = v.Shake = v.Flash = 0f;
            v.Pop = v.AnimScale = 1f;
            v.AnimId = null;
            v.Cg.alpha = 1f;
            v.Rt.localRotation = Quaternion.identity;
            v.Rt.SetAsLastSibling();
            return v;
        }

        void Recycle(CoinView v)
        {
            if (v == null) return;
            v.Rt.gameObject.SetActive(false);
            pool.Add(v);
        }

        void SetValue(CoinView v, int value)
        {
            v.Value = value;
            v.Coin.sprite = Theme.Canvas(Theme.CoinId(value));
            v.AnimId = null;
        }

        CoinView MakeCoin(int i, int value)
        {
            var v = NewView();
            v.Cell = i;
            SetValue(v, value);
            v.Rt.anchoredPosition = U(CellCentre(i));
            bool crate = S.IsCrate(i);
            v.Crate.enabled = v.CrateShadow.enabled = crate;
            v.Crate.sprite = Theme.S("box");
            v.Crate.color = Color.white;
            v.Crate.rectTransform.localScale = Vector3.one;
            return v;
        }

        public void Rebuild(bool popIn)
        {
            StopAllCoroutines();
            Busy = false;
            CancelChain();
            for (int i = 0; i < views.Length; i++) { Recycle(views[i]); views[i] = null; }
            for (int i = 0; i < views.Length; i++)
            {
                if (S.Cells[i] <= 0) continue;
                views[i] = MakeCoin(i, S.Cells[i]);
                if (popIn) views[i].Pop = 0f;
            }
            SetHot(S.HotCell);
            if (popIn) StartCoroutine(PopAll(Motion.D(0.28f), true));
        }

        IEnumerator PopAll(float dur, bool stagger)
        {
            float t = 0f;
            while (t < dur + (stagger ? 0.2f : 0f))
            {
                t += Time.deltaTime;
                for (int i = 0; i < views.Length; i++)
                {
                    var v = views[i];
                    if (v == null) continue;
                    float delay = stagger && !Motion.Reduce ? (i % cols) * 0.018f + (i / cols) * 0.012f : 0f;
                    float k = Mathf.Clamp01((t - delay) / dur);
                    v.Pop = Motion.Reduce ? 1f : Ui.EaseOutBack(k, 2.2f);
                    v.Cg.alpha = Motion.Reduce ? k : 1f;
                }
                yield return null;
            }
            foreach (var v in views) if (v != null) { v.Pop = 1f; v.Cg.alpha = 1f; }
        }

        public void SetHot(int i) { hotCell = i; showHot = app.RunIsCompound; }

        // ------------------------------------------------------------------ per frame

        void Update()
        {
            float dt = Time.deltaTime;
            HandleInput();
            float t = Time.time;
            int fingerCell = chain.Count > 0 ? chain[chain.Count - 1] : ghostChain.Count > 0 ? ghostChain[ghostChain.Count - 1] : -1;
            float pulse = Motion.Reduce ? 0.5f : 0.5f + 0.5f * Mathf.Sin(t * Mathf.PI * 2f * 1.1f);
            for (int i = 0; i < views.Length; i++)
            {
                var v = views[i];
                if (v == null) continue;
                float rate = 1f - Mathf.Exp(-dt * 26f);
                bool lifted = v.Selected || v.Ghost;
                v.Lift += ((lifted ? 1f : 0f) - v.Lift) * rate;
                if (Motion.Reduce) v.Lift = lifted ? 1f : 0f;
                // flip / spin frames
                float animScale = 1f;
                if (v.AnimId != null) animScale = StepAnim(v, dt);
                float diam = Theme.CoinDiameter(v.Value) * cell;
                // round 4: a selected coin lifts 2 pt and scales 1.06
                float sel = Mathf.Lerp(1f, 1.06f, v.Lift);
                float s = sel * v.Pop * (1f + 0.08f * v.Flash) * v.AnimScale;
                float coinPx = cell * (v.AnimId != null ? Theme.A(v.AnimId)?.CanvasCells ?? 1.25f : 1f);
                v.Coin.rectTransform.sizeDelta = new Vector2(coinPx, coinPx);
                v.Coin.rectTransform.localScale = Vector3.one * s;
                // shadow: resting (0.03, 0.065) x diam at 75%, lifted (0.06, 0.12) at 60%; it scales with the coin
                // contact shadow: larger and softer than the design's, offset down-right so every coin lifts (owner review)
                float sd = diam * 1.78f * Mathf.Lerp(1f, 1.04f, v.Lift) * s * animScale;
                var sr = v.Shadow.rectTransform;
                sr.sizeDelta = new Vector2(sd, sd);
                sr.anchoredPosition = new Vector2(Mathf.Lerp(0.05f, 0.07f, v.Lift) * diam, -Mathf.Lerp(0.09f, 0.13f, v.Lift) * diam) + new Vector2(0, Mathf.Lerp(0, 2f, v.Lift));
                v.Shadow.color = new Color(1, 1, 1, Mathf.Lerp(0.9f, 0.65f, v.Lift) * (v.Crate.enabled ? 0f : 1f));
                // boxes cover 92% of the cell on a square shadow
                if (v.Crate.enabled)
                {
                    float bs = cell * 0.92f;
                    var bi = Theme.I("box");
                    float a = bi != null ? bi.Aspect : 1f;
                    v.Crate.rectTransform.sizeDelta = a >= 1 ? new Vector2(bs, bs / a) : new Vector2(bs * a, bs);
                    v.CrateShadow.rectTransform.sizeDelta = new Vector2(bs * 1.6f, bs * 1.6f);
                    v.CrateShadow.rectTransform.anchoredPosition = new Vector2(0.03f * bs, -0.05f * bs);
                    v.CrateShadow.color = new Color(1, 1, 1, 0.6f);
                }
                // round 4: each selected coin wears a golden ring hugging its edge (green when the sum is a valid target)
                bool ringOn = (v.Selected || v.Ghost) && v.Lift > 0.02f && !v.Crate.enabled;
                v.SelRing.enabled = ringOn;
                if (ringOn)
                {
                    var want = Theme.S(selValid ? "sel_ring_valid" : "sel_ring");
                    if (v.SelRing.sprite != want) v.SelRing.sprite = want;
                    float rs2 = diam * s * animScale + 6f;
                    v.SelRing.rectTransform.sizeDelta = new Vector2(rs2, rs2);
                    v.SelRing.color = new Color(1, 1, 1, v.Lift * (v.Ghost && !v.Selected ? ghostAlpha : 1f));
                }
                bool hot = showHot && i == hotCell && !Busy;
                v.Ring.enabled = hot;
                if (hot)
                {
                    float rs = cell * 52f / 57.67f * (1f + 0.045f * pulse);
                    v.Ring.rectTransform.sizeDelta = new Vector2(rs, rs);
                    v.Ring.color = new Color(1, 1, 1, 0.7f + 0.3f * pulse);
                }
                if (v.Flash > 0f) v.Flash = Mathf.Max(0f, v.Flash - dt / 0.35f);
                if (!v.Animating)
                {
                    v.Cg.alpha = v.Hidden ? 0f : 1f;
                    Vector2 p = CellCentre(v.Cell) - new Vector2(0, 2f * v.Lift);
                    if (v.Shake > 0f)
                    {
                        v.Shake = Mathf.Max(0f, v.Shake - dt);
                        if (!Motion.Reduce) p.x += Mathf.Sin(v.Shake * 70f) * 5f * (v.Shake / 0.3f);
                    }
                    v.Rt.anchoredPosition = U(p);
                }
            }
            if (sumTag.Active) PlaceTag(dt);
            UpdateGuide(t);
        }

        /// <summary>Advance a coin's flip / spin frames; returns the baked lift scale of the frame (for the shadow).</summary>
        float StepAnim(CoinView v, float dt)
        {
            var a = Theme.A(v.AnimId);
            if (a == null) { v.AnimId = null; v.Coin.sprite = Theme.Canvas(Theme.CoinId(v.Value)); return 1f; }
            v.AnimT += dt * 1000f;
            float acc = 0f;
            int f = 0;
            float total = 0f;
            foreach (var m in a.Ms) total += m > 0 ? m : 0f;
            float t = v.AnimLoop ? Mathf.Repeat(v.AnimT, Mathf.Max(1f, total)) : v.AnimT;
            for (f = 0; f < a.Frames.Length - 1; f++) { acc += a.Ms[f]; if (t < acc) break; }
            v.Coin.sprite = Theme.Canvas(a.Frames[f]);
            if (!v.AnimLoop && v.AnimT >= total)
            {
                v.AnimId = null;
                v.Coin.sprite = Theme.Canvas(Theme.CoinId(v.Value));
                return 1f;
            }
            if (v.AnimId.EndsWith("_flip"))
            {
                float[] lift = { 1.04f, 1.08f, 1.11f, 1.12f, 1.12f, 1.10f, 1.07f, 1.03f, 1f, 1f, 1f, 1f };
                return lift[Mathf.Min(f, lift.Length - 1)];
            }
            return 1f;
        }

        void PlayAnim(CoinView v, string kind, bool loop)
        {
            string id = "coin_" + Theme.CoinKey(v.Value) + "_" + kind;
            if (Theme.A(id) == null || Motion.Reduce) return;
            v.AnimId = id;
            v.AnimT = 0f;
            v.AnimLoop = loop;
        }

        // ------------------------------------------------------------------ input

        bool PointerState(out Vector2 screen, out bool down, out bool held, out bool up, out bool overUi)
        {
            screen = Vector2.zero;
            down = held = up = overUi = false;
            if (Input.touchCount > 0)
            {
                Touch? tt = null;
                for (int i = 0; i < Input.touchCount; i++)
                {
                    var t = Input.GetTouch(i);
                    if (dragging ? t.fingerId == fingerId : t.phase == TouchPhase.Began) { tt = t; break; }
                }
                if (tt == null) return false;
                var touch = tt.Value;
                screen = touch.position;
                down = touch.phase == TouchPhase.Began;
                up = touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled;
                held = !up;
                if (down) fingerId = touch.fingerId;
                overUi = down && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(touch.fingerId);
                return true;
            }
            if (!Input.mousePresent && !dragging) return false;
            screen = Input.mousePosition;
            down = Input.GetMouseButtonDown(0);
            up = Input.GetMouseButtonUp(0);
            held = Input.GetMouseButton(0);
            overUi = down && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            return true;
        }

        bool ToBoard(Vector2 screen, out Vector2 b)
        {
            Vector2 l;
            bool ok = RectTransformUtility.ScreenPointToLocalPointInRectangle(inner, screen, null, out l);
            b = new Vector2(l.x, -l.y);
            return ok;
        }

        int CellAt(Vector2 p, bool start)
        {
            int c = Mathf.FloorToInt((p.x - fp) / cell), r = Mathf.FloorToInt((p.y - fp) / cell);
            if (c < 0 || r < 0 || c >= cols || r >= rows) return -1;
            int i = r * cols + c;
            if (start) return i;
            return (p - CellCentre(i)).magnitude <= HitRadius * cell ? i : -1;
        }

        void HandleInput()
        {
            if (DemoDriving) return;
            Vector2 screen;
            bool down, held, up, overUi;
            if (!PointerState(out screen, out down, out held, out up, out overUi)) return;
            if (!app.CanPlay || Busy)
            {
                if (dragging) CancelChain();
                return;
            }
            Vector2 p;
            ToBoard(screen, out p);
            if (down && !dragging && !overUi)
            {
                int i = CellAt(p, true);
                if (Restrict && i >= 0 && Array.IndexOf(lit, i) < 0) { ShakeLit(); return; }
                if (i >= 0 && S.Cells[i] > 0 && !S.IsCrate(i))
                {
                    dragging = true;
                    offBoard = false;
                    moved = false;
                    capHitThisDrag = false;
                    diagonalSent = false;
                    downScreen = screen;
                    PauseCoach(true);
                    lastLocal = p;
                    chainStart = Time.realtimeSinceStartup;
                    chain.Clear();
                    AddCell(i);
                }
                return;
            }
            if (!dragging) return;
            if (held || up)
            {
                if ((screen - downScreen).magnitude > 12f) moved = true;
                float dist = (p - lastLocal).magnitude;
                int steps = Mathf.Max(1, Mathf.CeilToInt(dist / (cell * 0.18f)));
                for (int k = 1; k <= steps; k++) Probe(Vector2.Lerp(lastLocal, p, k / (float)steps));
                lastLocal = p;
                bool off = OffBoard(p);
                if (off != offBoard) { offBoard = off; ChainChanged(false); }
            }
            if (up)
            {
                dragging = false;
                fingerId = -1;
                if (offBoard) { offBoard = false; OffBoardCancels++; SoftCancel(true); return; }
                Release();
            }
        }

        bool OffBoard(Vector2 p)
        {
            float m = cell * 0.35f;
            return p.x < fp - m || p.y < fp - m || p.x > fp + cols * cell + m || p.y > fp + rows * cell + m;
        }

        void Probe(Vector2 p)
        {
            int i = CellAt(p, false);
            if (i < 0 || chain.Count == 0) return;
            int last = chain[chain.Count - 1];
            if (i == last) return;
            if (chain.Count >= 2 && i == chain[chain.Count - 2]) { RemoveLast(); return; }
            if (!chain.Contains(i) && !S.Topo.Adjacent(last, i) && !diagonalSent)
            {
                int dc = Mathf.Abs(i % cols - last % cols), dr = Mathf.Abs(i / cols - last / cols);
                if (dc == 1 && dr == 1 && S.Cells[i] > 0) { diagonalSent = true; app.OnReactive(Hint.Diagonal, 0); }
            }
            if (chain.Contains(i) || !S.Topo.Adjacent(last, i) || S.Cells[i] <= 0 || S.IsCrate(i)) return;
            if (Restrict && Array.IndexOf(lit, i) < 0) { ShakeLit(); return; }
            if (chain.Count >= app.Cfg.EffectiveMaxChain) { CapFeedback(); return; }
            AddCell(i);
        }

        public void AddCell(int i)
        {
            chain.Add(i);
            var v = views[i];
            v.Selected = true;
            v.Rt.SetParent(chainLayer, false);
            v.Rt.SetAsLastSibling();
            app.Sfx.Tick(chain.Count - 1);
            if (chain.Count == 1) { Tween.Kill(regionGroup); regionGroup.alpha = 1f; }
            ChainChanged(true);
        }

        void RemoveLast()
        {
            int i = chain[chain.Count - 1];
            chain.RemoveAt(chain.Count - 1);
            Deselect(i);
            app.Sfx.Tick(Mathf.Max(0, chain.Count - 1));
            ChainChanged(false);
        }

        void Deselect(int i)
        {
            var v = views[i];
            if (v == null) return;
            v.Selected = false;
            v.Rt.SetParent(coinLayer, false);
        }

        void CapFeedback()
        {
            if (Time.time - capFeedbackAt < 0.35f) return;
            capFeedbackAt = Time.time;
            var v = views[chain[chain.Count - 1]];
            if (v != null) v.Shake = 0.3f;
            tagShake = 0.3f;
            app.Sfx.Buzz();
            app.Log.CapHits++;
            capHitThisDrag = true;
            app.OnReactive(Hint.OverCap, app.Cfg.EffectiveMaxChain);
        }

        void Release()
        {
            if (chain.Count == 0) return;
            int[] path = chain.ToArray();
            int sum;
            string reason;
            bool ok = path.Length >= 2 && Rules.ValidatePath(S, path, out sum, out reason);
            long dragMs = (long)((Time.realtimeSinceStartup - chainStart) * 1000f);
            if (Restrict && !MatchesLit(path)) { SoftCancel(path.Length >= 2); ShakeLit(); PauseCoach(false); return; }
            if (!ok)
            {
                int total = 0;
                foreach (int c in path) total += S.Cells[c];
                if (path.Length == 1 && !moved) app.OnReactive(Hint.TapNoDrag, 0);
                else if (path.Length >= 2 && total < GameConfig.Dollar && !capHitThisDrag) app.OnReactive(Hint.InvalidSum, total);
                SoftCancel(path.Length >= 2);
                PauseCoach(false);
                return;
            }
            ClearChainVisuals();
            chain.Clear();
            app.CommitChain(path, dragMs);
        }

        /// <summary>Release on a sum that makes nothing, or off the board: no move spent; the region fades in 160 ms.</summary>
        void SoftCancel(bool counted)
        {
            if (counted) { app.Sfx.Cancel(); app.Log.Cancels++; SoftCancels++; }
            dragging = false;
            foreach (int c in chain) Deselect(c);
            chain.Clear();
            sumTag.Hide();
            var g = regionGroup;
            Tween.Run(0.16f, k => g.alpha = 1f - Ui.EaseOutCubic(k), () => { HideRegion(); g.alpha = 1f; }, g);
            app.OnChainChanged(null, 0, false);
        }

        public void CancelChain()
        {
            dragging = false;
            offBoard = false;
            foreach (int c in chain) Deselect(c);
            chain.Clear();
            ClearChainVisuals();
            app.OnChainChanged(null, 0, false);
        }

        void HideRegion()
        {
            foreach (var i in regionFills) i.gameObject.SetActive(false);
            foreach (var i in regionEdges) i.gameObject.SetActive(false);
        }

        void ClearChainVisuals()
        {
            Tween.Kill(regionGroup);
            regionGroup.alpha = 1f;
            HideRegion();
            sumTag.Hide();
        }

        // ------------------------------------------------------------------ chain feedback

        void ChainChanged(bool added)
        {
            int[] path = chain.ToArray();
            int sum = 0;
            foreach (int c in path) sum += S.Cells[c];
            int d;
            string reason;
            bool valid = path.Length >= 2 && Rules.ValidatePath(S, path, out d, out reason);
            DrawRegion(chain, sum, valid && !offBoard, offBoard);
            if (added && !Motion.Reduce && chain.Count > 0) GrowLast();
            UpdateTag(path, sum, valid);
            app.OnChainChanged(path, sum, valid);
        }

        Image Pooled(List<Image> list, int i, string name)
        {
            while (list.Count <= i)
            {
                var img = Ui.Image(name, regionLayer, Art.RoundRect);
                img.rectTransform.anchorMin = img.rectTransform.anchorMax = new Vector2(0, 1);
                img.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                img.material = regionMat;
                list.Add(img);
            }
            var r = list[i];
            r.gameObject.SetActive(true);
            return r;
        }

        bool selValid;
        float ghostAlpha = 1f;

        /// <summary>Round 4: each selected cell's tile gets a soft fill at 45% with the tile's own rounded corners (warm yellow
        /// while building, green on a valid target, coral over a dollar); no outline round the group. The rings on the
        /// coins (Update) carry the state too.</summary>
        void DrawRegion(List<int> cells, int sum, bool valid, bool off)
        {
            int n = cells.Count;
            bool over = sum > GameConfig.Dollar && !off;
            selValid = valid && !off;
            Color fill = Theme.C(over ? "over" : valid ? "valid" : "select", 0.45f);
            if (!over && !valid) fill = new Color(1f, 0.86f, 0.42f, 0.45f);     // a warmer yellow than the select token
            if (off) fill.a = 0.25f;
            const float ins = 2f;
            float side = cell - 2f * ins, radius = 0.14f * cell;
            int fi = 0;
            foreach (int c in cells) PlaceRegion(Pooled(regionFills, fi++, "RegionFill"), CellCentre(c), new Vector2(side, side), fill, radius);
            for (int i = fi; i < regionFills.Count; i++) regionFills[i].gameObject.SetActive(false);
            for (int i = 0; i < regionEdges.Count; i++) regionEdges[i].gameObject.SetActive(false);
            for (int i = 0; i < fi; i++) regionFills[i].transform.SetAsLastSibling();
        }

        /// <summary>The region grows into a newly added cell: its pieces scale up from 0.6 in 60 ms (G.4).</summary>
        void GrowLast()
        {
            int n = chain.Count;
            var grow = new List<RectTransform>();
            // pieces of the last cell: fill n-1, edge n-1 (cells first, then bridges, in DrawRegion's order)
            if (n - 1 < regionFills.Count) grow.Add(regionFills[n - 1].rectTransform);
            foreach (var rt in grow)
            {
                var r = rt;
                Tween.Run(0.06f, k => { if (r != null) r.localScale = Vector3.one * Mathf.Lerp(0.6f, 1f, Ui.EaseOutCubic(k)); }, () => { if (r != null) r.localScale = Vector3.one; }, r);
            }
        }

        void PlaceRegion(Image img, Vector2 centre, Vector2 size, Color c, float radius)
        {
            bool rounded = radius > 0.5f;
            img.sprite = rounded ? Art.RoundRect : Art.White;
            img.type = rounded ? Image.Type.Sliced : Image.Type.Simple;
            if (rounded) img.pixelsPerUnitMultiplier = 13f / radius;
            img.color = c;
            var rt = img.rectTransform;
            rt.anchoredPosition = U(centre);
            rt.sizeDelta = size;
            if (!Tween.Busy(rt)) rt.localScale = Vector3.one;
        }

        static string CoinName(int v) { return v == 5 ? "nickel" : v == 10 ? "dime" : v == 25 ? "quarter" : v == 50 ? "half dollar" : v + "¢ coin"; }

        /// <summary>Sum tag: the running sum while building; on a valid sum the coin it will make (or the bill, with the streak
        /// multiplier) and a 2 pt valid_edge outline; over a dollar "Too much" (coral) with a 6 pt shake; off the board
        /// "Let go to cancel" (grey).</summary>
        void UpdateTag(int[] path, int sum, bool valid)
        {
            if (path.Length < 1) { sumTag.Hide(); return; }
            bool showCoin = valid && !offBoard;
            string text;
            Color col = Pal.Ink;
            string coin = null;
            string state = "building";
            if (offBoard) { text = "Let go to cancel"; col = Pal.Muted; state = "off"; }
            else if (sum == GameConfig.Dollar && valid)
            {
                int mult = app.Cfg.StreakMultiplier(StreakPreview(path));
                text = mult > 1 ? "$1 ×" + mult : "$1";
                coin = "bill";
                state = "valid";
            }
            else if (valid) { text = sum + "¢"; coin = Theme.CoinId(sum); state = "valid"; }
            else if (sum == GameConfig.Dollar && app.Cfg.Bar == BarRule.FourQuarters) { text = "four 25s only"; state = "over"; col = Theme.C("coral_ink"); }
            else if (sum > GameConfig.Dollar) { text = "Too much"; col = Theme.C("coral_ink"); state = "over"; }
            else text = sum + "¢";
            bool popped = sumTag.Set(text, showCoin ? coin : null, col, state);
            sumTag.Label = showCoin ? "coin:" + (sum == GameConfig.Dollar ? "bill" : "coin_" + sum) : "sum:" + text;
            if (popped && state == "valid" && !Motion.Reduce) sumTag.Pop();
            if (sum > GameConfig.Dollar && !offBoard && path.Length >= 2 && sum - S.Cells[path[path.Length - 1]] <= GameConfig.Dollar) tagShake = 0.3f;
            PlaceTag(0f);
        }

        public int StreakPreview(int[] path)
        {
            if (S.HotCell >= 0 && Array.IndexOf(path, S.HotCell) >= 0) return S.Streak + 1;
            return 1;
        }

        /// <summary>Round 5: one rule for the live and the tutorial tag. The tag (a 30 pt pill) is centred on a cell boundary
        /// of the last coin, on the side the chain was heading: a step right puts it on the last cell's top-right corner,
        /// left on the top-left corner, up on the top edge, down on the bottom edge (diagonals on the matching corner);
        /// a single coin uses the top edge. Its centre is always on a horizontal cell boundary and the pill is 30 pt tall,
        /// so it never reaches a coin's centre (or numeral). Clamped inside the board frame.</summary>
        Vector2 TagPoint(List<int> list, int count)
        {
            int f = list[count - 1];
            var r = CellFrameRect(f);
            int dc = 0, dr = -1;
            if (count >= 2)
            {
                int pv = list[count - 2];
                dc = f % cols - pv % cols; dr = f / cols - pv / cols;
            }
            float x = dc > 0 ? r.xMax : dc < 0 ? r.x : r.center.x;
            float y = dr > 0 ? r.yMax : r.y;
            return new Vector2(x, y);
        }

        Rect TagClamp => new Rect(boardRect.x + 2f, boardRect.y + 2f, boardRect.width - 4f, boardRect.height - 4f);

        void PlaceTag(float dt)
        {
            var list = chain.Count > 0 ? chain : ghostChain;
            if (list.Count == 0) return;
            var pt = TagPoint(list, list.Count);
            if (tagShake > 0f) { tagShake = Mathf.Max(0f, tagShake - dt); if (!Motion.Reduce) pt.x += Mathf.Sin(tagShake * 70f) * 6f * (tagShake / 0.3f); }
            sumTag.PlaceAt(pt.x, pt.y, TagClamp);
        }

        // ------------------------------------------------------------------ demo / automation

        public int[] FindDemoPath(int maxLen = 6, bool preferBar = true)
        {
            int[] best = null;
            int bestScore = -1;
            var path = new List<int>();
            int cap = Math.Min(maxLen, app.Cfg.EffectiveMaxChain);
            for (int start = 0; start < S.Cells.Length; start++)
            {
                path.Clear();
                path.Add(start);
                Dfs(path, S.Cells[start], cap, preferBar, ref best, ref bestScore);
            }
            return best;
        }

        void Dfs(List<int> path, int sum, int cap, bool preferBar, ref int[] best, ref int bestScore)
        {
            if (sum > 100) return;
            if (path.Count >= 2)
            {
                int d;
                string r;
                var arr = path.ToArray();
                if (Rules.ValidatePath(S, arr, out d, out r))
                {
                    int score = (sum == 100 ? (preferBar ? 1000 : 1) : sum) * 10 + path.Count;
                    if (score > bestScore) { bestScore = score; best = arr; }
                }
            }
            if (path.Count >= cap) return;
            int last = path[path.Count - 1];
            for (int k = S.Topo.NbrStart[last]; k < S.Topo.NbrStart[last + 1]; k++)
            {
                int n = S.Topo.Nbr[k];
                if (path.Contains(n) || S.Cells[n] <= 0 || S.IsCrate(n)) continue;
                path.Add(n);
                Dfs(path, sum + S.Cells[n], cap, preferBar, ref best, ref bestScore);
                path.RemoveAt(path.Count - 1);
            }
        }

        public void DemoBegin() { DemoDriving = true; chain.Clear(); chainStart = Time.realtimeSinceStartup; }
        public void DemoRelease() { DemoDriving = false; Release(); }

        /// <summary>Cell area in normalised screen coordinates (0..1, origin top-left).</summary>
        public Rect GridScreenRect()
        {
            var c = new Vector3[4];
            inner.GetWorldCorners(c);
            float sx = (c[2].x - c[0].x) / boardRect.width, sy = (c[2].y - c[0].y) / boardRect.height;
            float x0 = c[0].x + fp * sx, x1 = c[2].x - fp * sx, y1 = c[2].y - fp * sy, y0 = c[0].y + fp * sy;
            return new Rect(x0 / Screen.width, 1f - y1 / Screen.height, (x1 - x0) / Screen.width, (y1 - y0) / Screen.height);
        }

        // ------------------------------------------------------------------ commit animation

        public void PlayCommit(int[] path, MoveTrace trace, RectTransform bankTarget, Action<int> onBarArrive, Action onSettled)
        {
            StartCoroutine(CommitRoutine(path, trace, bankTarget, onBarArrive, onSettled));
        }

        IEnumerator CommitRoutine(int[] path, MoveTrace tr, RectTransform bankTarget, Action<int> onBarArrive, Action onSettled)
        {
            Busy = true;
            hotCell = -1;
            int n = path.Length, last = path[n - 1];
            bool bar = tr.Result.Sum == GameConfig.Dollar;
            var pts = new Vector2[n];
            for (int i = 0; i < n; i++) pts[i] = Lifted(path[i]);
            var cum = new float[n];
            for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + (pts[i] - pts[i - 1]).magnitude;

            // 1. absorbed coins spin (hybrid strip) and slide along the path into the last cell, shrinking (180 ms)
            var sliding = new List<KeyValuePair<CoinView, int>>();
            for (int i = 0; i < n - 1; i++)
            {
                var v = views[path[i]];
                if (v == null) continue;
                v.Animating = true;
                PlayAnim(v, "spin", true);
                sliding.Add(new KeyValuePair<CoinView, int>(v, i));
                views[path[i]] = null;
            }
            if (sliding.Count > 0) { FlipMerges++; SpinAbsorbs += sliding.Count; }
            var lastView = views[last];
            if (lastView != null) { lastView.Hidden = false; lastView.Cg.alpha = 1f; }
            float slideDur = Motion.D(0.18f), t = 0f;
            while (t < slideDur)
            {
                t += Time.deltaTime;
                float k = Ui.EaseInOutCubic(t / slideDur);
                foreach (var kv in sliding)
                {
                    float s = Mathf.Lerp(cum[kv.Value], cum[n - 1], k);
                    kv.Key.Rt.anchoredPosition = U(PointAlong(pts, cum, s));
                    kv.Key.Cg.alpha = k < 0.75f ? 1f : Mathf.Lerp(1f, 0f, (k - 0.75f) / 0.25f);
                    kv.Key.Pop = Motion.Reduce ? 1f : Mathf.Lerp(1f, 0.7f, k);
                }
                yield return null;
            }
            foreach (var kv in sliding) { kv.Key.Selected = false; kv.Key.Animating = false; kv.Key.AnimId = null; Recycle(kv.Key); }

            // 2. merge: the last cell flips into the new coin (hybrid flip, lands on the still) - or a bill flies to the jar
            if (bar)
            {
                views[last] = null;
                if (lastView != null) { lastView.Selected = false; Recycle(lastView); }
                app.Sfx.Chime(tr.Result.Streak);
                StartCoroutine(BillFlight(Lifted(last), bankTarget, tr.Result.Banked, onBarArrive));
            }
            else if (lastView != null)
            {
                lastView.Selected = false;
                lastView.Rt.SetParent(coinLayer, false);
                SetValue(lastView, tr.Result.Created);
                PlayAnim(lastView, "flip", false);
                if (Motion.Reduce || Theme.A("coin_" + Theme.CoinKey(tr.Result.Created) + "_flip") == null) lastView.Flash = 1f;
                app.Sfx.Clink(tr.Result.Created);
                app.OnMergeGain(tr.Result.Created, ToFrame(Lifted(last)));
            }
            foreach (var e in tr.Events)
            {
                if (e.Kind == MoveEventKind.TileClear) ClearSlipFx(e.To);
                else if (e.Kind == MoveEventKind.CrateOpen) OpenBoxFx(e.From);
                else if (e.Kind == MoveEventKind.GoalComplete) app.OnGoalComplete(e.From);
            }
            yield return new WaitForSeconds(Motion.D(tr.CountOf(MoveEventKind.CrateOpen) > 0 ? 0.14f : 0.06f));

            // 3. gravity + staggered refill from the trace
            var moving = new List<Fall>();
            var spawnIndex = new int[cols];
            var topRow = new int[cols];
            for (int c = 0; c < cols; c++) { topRow[c] = 0; while (topRow[c] < rows - 1 && S.Topo.IsHole(topRow[c] * cols + c)) topRow[c]++; }
            foreach (var e in tr.Events)
            {
                if (e.Kind == MoveEventKind.Fall)
                {
                    var v = views[e.From];
                    views[e.From] = null;
                    if (v == null) v = MakeCoin(e.To, e.Value);
                    v.Cell = e.To;
                    views[e.To] = v;
                    moving.Add(new Fall { V = v, From = CellCentre(e.From), To = CellCentre(e.To), Rows = (e.To - e.From) / cols, Delay = 0f });
                }
                else if (e.Kind == MoveEventKind.Spawn)
                {
                    int col = e.To % cols, row = e.To / cols;
                    int k = spawnIndex[col]++;
                    var v = MakeCoin(e.To, e.Value);
                    views[e.To] = v;
                    float delay = Motion.Reduce ? 0f : col * 0.018f + k * 0.03f;
                    int crateRow = -1;
                    for (int r = row - 1; r >= 0 && crateRow < 0; r--) if (S.IsCrate(r * cols + col)) crateRow = r;
                    if (crateRow >= 0)
                    {
                        v.Rt.SetAsFirstSibling();
                        CrateSlides++;
                        moving.Add(new Fall { V = v, From = CellCentre(col, crateRow), To = CellCentre(e.To), Rows = Mathf.Max(1, row - crateRow), Delay = delay, FadeIn = true });
                    }
                    else
                    {
                        float startRow = topRow[col] - 1 - k - 0.4f;
                        moving.Add(new Fall { V = v, From = CellCentre(col, startRow), To = CellCentre(e.To), Rows = Mathf.Max(1, Mathf.RoundToInt(row - startRow)), Delay = delay, FadeIn = true });
                    }
                }
            }
            float maxEnd = 0f;
            foreach (var f in moving)
            {
                f.V.Animating = true;
                f.V.Rt.anchoredPosition = U(f.From);
                f.Dur = Motion.D(Mathf.Min(0.32f, 0.15f + 0.03f * f.Rows));
                maxEnd = Mathf.Max(maxEnd, f.Delay + f.Dur);
            }
            t = 0f;
            while (t < maxEnd)
            {
                t += Time.deltaTime;
                foreach (var f in moving)
                {
                    float hop;
                    float k = Ui.FallBounce((t - f.Delay) / f.Dur, out hop);
                    Vector2 p = Vector2.LerpUnclamped(f.From, f.To, k);
                    p.y -= Motion.Reduce ? 0f : hop * cell * 0.06f;
                    f.V.Rt.anchoredPosition = U(p);
                    // refills enter from above the board: they fade in while inside the frame band
                    f.V.Cg.alpha = f.FadeIn ? Mathf.Clamp01((t - f.Delay) / (f.Dur * 0.45f)) : 1f;
                }
                yield return null;
            }
            foreach (var f in moving) { f.V.Animating = false; f.V.Pop = 1f; f.V.Cg.alpha = 1f; f.V.Rt.anchoredPosition = U(f.To); }

            // 4. dead board: shrink, swap in the revived layout, pop back
            if (tr.CountOf(MoveEventKind.DeadBoard) > 0)
            {
                app.DeadBoards++;
                app.Toast("No moves left — shuffling.", 1.6f);
                float d = Motion.D(0.16f);
                t = 0f;
                while (t < d) { t += Time.deltaTime; foreach (var v in views) if (v != null) { if (Motion.Reduce) v.Cg.alpha = 1f - t / d; else v.Pop = Mathf.Lerp(1f, 0.05f, t / d); } yield return null; }
                for (int i = 0; i < views.Length; i++) { Recycle(views[i]); views[i] = null; }
                for (int i = 0; i < views.Length; i++) if (tr.BoardAfter[i] > 0) { views[i] = MakeCoin(i, tr.BoardAfter[i]); views[i].Pop = 0f; }
                app.Sfx.Pop();
                yield return PopAll(Motion.D(0.24f), true);
            }

            // 5. views must mirror the state exactly
            bool ok = true;
            for (int i = 0; i < views.Length; i++)
            {
                int want = S.Cells[i];
                if ((views[i] == null) != (want <= 0) || (views[i] != null && views[i].Value != want)) { ok = false; break; }
            }
            if (!ok) { Debug.LogWarning("CoinChain: board view out of sync with state; rebuilding"); Rebuild(false); }
            SetHot(S.HotCell);
            Busy = false;
            onSettled?.Invoke();
        }

        sealed class Fall { public CoinView V; public Vector2 From, To; public int Rows; public float Dur, Delay; public bool FadeIn; }

        /// <summary>IOU paid: the slip goes; a small red PAID stamp slams onto the plain tile and fades out (0.9 s).</summary>
        void ClearSlipFx(int i)
        {
            Image s;
            if (!slips.TryGetValue(i, out s) || s == null) return;
            app.Sfx.Pop();
            slips.Remove(i);
            // the slip shows PAID briefly (a small slam), then fades to the plain tile
            s.sprite = Theme.Canvas("iou_paid");
            var rt = s.rectTransform;
            var st = s;
            Tween.Run(1.0f, k =>
            {
                if (st == null) return;
                if (!Motion.Reduce) rt.localScale = Vector3.one * (k < 0.2f ? Mathf.LerpUnclamped(1.12f, 1f, Ui.EaseOutBack(k / 0.2f, 1.4f)) : 1f);
                st.color = new Color(1, 1, 1, k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f);
            }, () => { if (st != null) Destroy(st.gameObject); });
        }

        /// <summary>The frame hides while a popup sits over play (it read as a second frame beside the card).</summary>
        /// <summary>Under a popup the whole board (frame, tiles, coins) is hidden: the popup cards are a little narrower than
        /// the board, and its checker edge showed as dark bars either side of the card (round 2).</summary>
        public void SetFrameVisible(bool on)
        {
            if (frameImg != null && frameImg.enabled != on) frameImg.enabled = on;
            if (inner == null) return;
            var g = inner.GetComponent<CanvasGroup>();
            if (g == null) g = inner.gameObject.AddComponent<CanvasGroup>();
            float a = on ? 1f : 0f;
            if (g.alpha != a) g.alpha = a;
        }

        /// <summary>Box opens: the torn box shows, then fades and grows away.</summary>
        void OpenBoxFx(int i)
        {
            var v = views[i];
            if (v == null) return;
            app.Sfx.Clink(10);
            v.CrateShadow.enabled = false;
            var img = v.Crate;
            img.sprite = Theme.S("box_torn");
            var rt = img.rectTransform;
            Tween.Run(Motion.D(0.42f), k =>
            {
                if (img == null) return;
                if (!Motion.Reduce) rt.localScale = Vector3.one * Mathf.Lerp(1f, 1.18f, Ui.EaseOutCubic(k));
                img.color = new Color(1f, 1f, 1f, k < 0.45f ? 1f : 1f - (k - 0.45f) / 0.55f);
            }, () => { if (img != null) { img.enabled = false; img.color = Color.white; rt.localScale = Vector3.one; } });
            if (!Motion.Reduce) Tween.Run(0.22f, k => v.Pop = 1f + 0.12f * Mathf.Sin(k * Mathf.PI), () => v.Pop = 1f, v);
        }

        static Vector2 PointAlong(Vector2[] pts, float[] cum, float s)
        {
            for (int i = 1; i < pts.Length; i++)
            {
                if (s <= cum[i] || i == pts.Length - 1)
                {
                    float seg = cum[i] - cum[i - 1];
                    float k = seg > 0 ? Mathf.Clamp01((s - cum[i - 1]) / seg) : 1f;
                    return Vector2.Lerp(pts[i - 1], pts[i], k);
                }
            }
            return pts[pts.Length - 1];
        }

        /// <summary>A dollar: the bill pops up from the cell and arcs into the jar (420 ms), lands with a squash and one small
        /// bounce, then tucks in; the jar label counts up from the touch (G.4).</summary>
        IEnumerator BillFlight(Vector2 fromBoard, RectTransform target, int banked, Action<int> onArrive)
        {
            var rt = Ui.Rect("FlyingBill", fx);
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0.5f, 0.5f);
            var info = Theme.I("bill_fly");
            float bw = cell * 1.1f, bh = info != null ? bw / info.Aspect : bw * 0.7f;
            var img = Ui.Image("Bill", rt, Theme.S(Theme.Has("bill_fly") ? "bill_fly" : "bill"));
            Ui.Stretch(img.rectTransform);
            rt.sizeDelta = new Vector2(bw, bh);
            Vector2 a = ToFrame(fromBoard);
            Vector2 b = app.FramePointOf(target, new Vector2(0.5f, 0.45f));
            Vector2 ctrl = new Vector2((a.x + b.x) * 0.5f + (a.x < app.FrameW / 2f ? 90f : -90f), Mathf.Min(a.y, b.y) - 90f);
            float appear = Motion.D(0.1f), fly = Motion.D(0.42f), t = 0f;
            while (t < appear)
            {
                t += Time.deltaTime;
                float k = Ui.EaseOutCubic(t / appear);
                rt.anchoredPosition = new Vector2(a.x, -a.y);
                rt.localScale = Vector3.one * (Motion.Reduce ? 1f : Mathf.Lerp(0.6f, 1.3f, k));
                yield return null;
            }
            t = 0f;
            while (t < fly)
            {
                t += Time.deltaTime;
                float k = Ui.EaseInOutCubic(t / fly), u = 1f - k;
                Vector2 p = u * u * a + 2f * u * k * ctrl + k * k * b;
                rt.anchoredPosition = new Vector2(p.x, -p.y);
                rt.localScale = Vector3.one * (Motion.Reduce ? 1f : Mathf.Lerp(1.3f, 0.6f, k));
                if (!Motion.Reduce) rt.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(k * Mathf.PI) * (a.x < app.FrameW / 2f ? -14f : 14f));
                yield return null;
            }
            rt.name = "LandedBill";
            rt.localRotation = Quaternion.identity;
            LandedBars++;
            onArrive?.Invoke(banked);
            float land = Motion.D(0.3f), s0 = 0.6f;
            t = 0f;
            while (t < land)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / land);
                float dy = 0f, sx = 1f, sy = 1f;
                if (!Motion.Reduce)
                {
                    if (k < 0.3f) { float q = k / 0.3f; dy = -10f * (1f - q * q); }
                    else if (k < 0.5f) { float q = (k - 0.3f) / 0.2f; sx = 1f + 0.14f * Mathf.Sin(q * Mathf.PI); sy = 1f - 0.18f * Mathf.Sin(q * Mathf.PI); }
                    else if (k < 0.85f) { float q = (k - 0.5f) / 0.35f; dy = -5f * Mathf.Sin(q * Mathf.PI); }
                }
                rt.anchoredPosition = new Vector2(b.x, -(b.y + dy));
                rt.localScale = new Vector3(s0 * sx, s0 * sy, 1f);
                yield return null;
            }
            Tween.Run(Motion.D(0.16f), k => { if (img != null) { img.color = new Color(1, 1, 1, 1f - k); rt.localScale = Vector3.one * s0 * (1f - 0.3f * k); rt.anchoredPosition = new Vector2(b.x, -(b.y + 10f * k)); } },
                () => { if (rt != null) Destroy(rt.gameObject); });
        }

        public void ShakeCell(int i) { if (views[i] != null) views[i].Shake = 0.3f; }

        // ------------------------------------------------------------------ coach (D.3 / F.20; screens2 tutorial)
        // The rest of the screen is dimmed 55% with a rounded cut-out around the lit cells (padded 2 pt); a ghost hand drags
        // across the lit coins (1.4 s loop, 0.4 s pause) and the coins it reaches lift over the region, with the sum sumTag in
        // sync. On forced steps only the lit cells accept a drag (others shake the lit path).

        public string BillSprite => "bill";
        public bool Restrict { get; private set; }
        int[] lit = new int[0];
        int[] fingerPath;
        bool fingerLoop, coachPaused, moved, diagonalSent, capHitThisDrag;
        Vector2 downScreen;
        float fingerT;
        RectTransform coachRoot, cutLayer, handRt;
        Image dimImg, handImg;
        SumTag ghostTag;
        readonly List<Image> cuts = new List<Image>(), suggest = new List<Image>();
        readonly List<int> ghostChain = new List<int>();
        readonly List<Image> guide = new List<Image>();
        public int FingerLoops, LitShakes;
        /// <summary>Debug (design comparison): hold the ghost hand at this time of its loop (s); &lt; 0 = run.</summary>
        public float FreezeCoachT = -1f;
        int dimCount;

        void EnsureCoachObjects()
        {
            if (coachRoot != null) return;
            coachRoot = Ui.Stretch(Ui.Rect("Coach", overlay));
            // stencil: clear, mark the cut-out (no colour), then the dim where the mark is not
            var clear = Ui.Image("StencilClear", coachRoot, Art.White);
            clear.material = StencilClearMat();
            Ui.Stretch(clear.rectTransform);
            cutLayer = Ui.Stretch(Ui.Rect("CutOut", coachRoot));
            // round 6: a lighter dim (40%) so the dimmed denominations stay readable
            dimImg = Ui.Image("CoachDim", coachRoot, Art.White, Theme.C(Theme.Str("scrim.coach.color", "navy"), 0.40f));
            var dm = new Material(Shader.Find("UI/Default"));
            dm.SetFloat("_Stencil", 2);
            dm.SetFloat("_StencilComp", (float)CompareFunction.NotEqual);
            dm.SetFloat("_StencilOp", (float)StencilOp.Keep);
            dm.SetFloat("_StencilReadMask", 255);
            dm.SetFloat("_StencilWriteMask", 0);
            dm.SetFloat("_ColorMask", 15);
            dimImg.material = dm;
            dimImg.rectTransform.anchorMin = dimImg.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            dimImg.rectTransform.sizeDelta = new Vector2(8000, 8000);
            ghostTag = new SumTag(coachRoot);
            handRt = Ui.Rect("GhostFinger", coachRoot);
            handRt.anchorMin = handRt.anchorMax = new Vector2(0, 1);
            var hi = Theme.I("hand_point");
            float hw = 80f, hh = hi != null ? hw / hi.Aspect : 64f;
            handRt.sizeDelta = new Vector2(hw, hh);
            handRt.pivot = new Vector2(0.03f, 1f - 0.70f);
            // round 6: turned 70 deg clockwise round the fingertip, so the finger points up-left at the coin and the hand runs
            // down-right away from it
            handRt.localEulerAngles = new Vector3(0, 0, -40f);
            handImg = Ui.Image("Hand", handRt, Theme.S("hand_point"), new Color(1, 1, 1, 0.92f));
            Ui.Stretch(handImg.rectTransform);
            // round 6: the sum tag draws above the hand
            ghostTag.Root.SetAsLastSibling();
            SetCoachVisible(false, false);
        }

        void SetCoachVisible(bool finger, bool dim)
        {
            if (coachRoot == null) return;
            handRt.gameObject.SetActive(finger);
            if (!finger) { ghostTag.Hide(); ClearGhost(); }
            dimImg.gameObject.SetActive(dim);
            cutLayer.gameObject.SetActive(dim);
        }

        public void ShowCoach(int[] path, bool restrict, bool loop)
        {
            EnsureCoachObjects();
            HideCoach();
            if (path == null || path.Length < 2) return;
            fingerPath = path;
            fingerLoop = loop;
            fingerT = 0f;
            coachPaused = false;
            Restrict = restrict;
            lit = restrict ? (int[])path.Clone() : new int[0];
            foreach (var c in cuts) if (c != null) Destroy(c.gameObject);
            cuts.Clear();
            foreach (var c in suggest) if (c != null) Destroy(c.gameObject);
            suggest.Clear();
            dimCount = 0;
            if (restrict)
            {
                var cm = StencilMat(2, false);
                // round 6: the cut-out is exactly the path's cells (no padding, no rim), and each suggested cell gets a
                // soft white fill at 60% with the tile's rounded corners (the selection style; coins stay full brightness)
                float ins = 2f, side = cell - 2f * ins;
                for (int i = 0; i < lit.Length; i++)
                {
                    cuts.Add(CutPiece(CellFrameRect(lit[i]), 0f, cm));
                    var f = Ui.Image("SuggestFill", markLayer, Art.RoundRect, new Color(1, 1, 1, 0.6f));
                    f.type = Image.Type.Sliced; f.pixelsPerUnitMultiplier = 13f / (0.14f * cell);
                    var p = CellCentre(lit[i]);
                    Ui.PlaceCentre(f.rectTransform, p.x, p.y, side, side);
                    suggest.Add(f);
                }
                for (int i = 0; i < S.Cells.Length; i++) if (Array.IndexOf(lit, i) < 0 && !S.Topo.IsHole(i)) dimCount++;
            }
            SetCoachVisible(true, restrict);
            coachRoot.SetAsLastSibling();
        }

        Image CutPiece(Rect r, float radius, Material m)
        {
            var img = Ui.Image("Cut", cutLayer, radius > 0 ? Art.RoundRect : Art.White);
            if (radius > 0) { img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = 13f / radius; }
            img.material = m;
            Ui.Place(img.rectTransform, r.x, r.y, r.width, r.height);
            return img;
        }

        /// <summary>Ring pulses on cells (a blocker being introduced). Object name "GuideMarker".</summary>
        public void ShowGuide(int[] cells)
        {
            foreach (var g in guide) if (g != null) Destroy(g.gameObject);
            guide.Clear();
            if (cells == null) return;
            foreach (int c in cells)
            {
                var p = CellCentre(c);
                var g = Ui.Sprite("GuideMarker", ghostLayer, "ring_white", p.x, p.y, cell, cell);
                guide.Add(g);
            }
        }

        public void HideCoach()
        {
            Restrict = false;
            lit = new int[0];
            fingerPath = null;
            dimCount = 0;
            foreach (var c in cuts) if (c != null) Destroy(c.gameObject);
            cuts.Clear();
            foreach (var c in suggest) if (c != null) Destroy(c.gameObject);
            suggest.Clear();
            SetCoachVisible(false, false);
        }

        public void HideGuide() { HideCoach(); ShowGuide(null); }

        void PauseCoach(bool pause)
        {
            coachPaused = pause;
            if (fingerPath == null) return;
            if (pause && !fingerLoop) { fingerPath = null; SetCoachVisible(false, false); return; }
            handRt.gameObject.SetActive(!pause);
            if (pause) { ghostTag.Hide(); ClearGhost(); }
            if (!pause) fingerT = 0f;
        }

        public bool CoachActive => fingerPath != null;
        public bool CoachLooping => fingerPath != null && fingerLoop;
        public int DimCells => dimCount;

        bool MatchesLit(int[] path)
        {
            if (path.Length != lit.Length) return false;
            foreach (int c in path) if (Array.IndexOf(lit, c) < 0) return false;
            return true;
        }

        void ShakeLit()
        {
            LitShakes++;
            foreach (int c in lit) if (c >= 0 && c < views.Length && views[c] != null) views[c].Shake = 0.25f;
        }

        void ClearGhost()
        {
            foreach (int c in ghostChain) if (c >= 0 && c < views.Length && views[c] != null) views[c].Ghost = false;
            ghostChain.Clear();
            if (chain.Count == 0) HideRegion();
        }

        void UpdateGuide(float t)
        {
            for (int i = 0; i < guide.Count; i++)
            {
                float k = Motion.Reduce ? 0.6f : 0.5f + 0.5f * Mathf.Sin(t * 5f + i);
                guide[i].color = new Color(1f, 1f, 1f, 0.45f + 0.55f * k);
                guide[i].rectTransform.localScale = Vector3.one * (1f + (Motion.Reduce ? 0f : 0.12f * k));
            }
            if (fingerPath == null || coachPaused || coachRoot == null) return;
            if (Busy || chain.Count > 0) { handRt.gameObject.SetActive(false); ghostTag.Hide(); ClearGhost(); return; }
            if (!handRt.gameObject.activeSelf) handRt.gameObject.SetActive(true);
            const float move = 1.4f, pause = 0.4f;
            fingerT += Time.deltaTime;
            if (FreezeCoachT >= 0f) fingerT = FreezeCoachT;
            if (fingerT > move + pause)
            {
                FingerLoops++;
                if (!fingerLoop) { fingerPath = null; SetCoachVisible(false, Restrict); return; }
                fingerT = 0f;
            }
            int n = fingerPath.Length;
            float k2 = Mathf.Clamp01(fingerT / move) * (n - 1);
            int seg = Mathf.Min(n - 2, Mathf.FloorToInt(k2));
            Vector2 a = CellFrameRect(fingerPath[seg]).center, b = CellFrameRect(fingerPath[seg + 1]).center;
            Vector2 pos = Vector2.Lerp(a, b, Ui.EaseInOutCubic(Mathf.Clamp01(k2 - seg)));
            // round 6: only the fingertip touches the coin, at its lower-right rim (30% of the radius inside the edge); the
            // hand runs down-right away from it, clear of the selected coins' numerals
            int under = fingerPath[Mathf.Clamp(Mathf.FloorToInt(k2 + 0.5f), 0, n - 1)];
            float rad = Theme.CoinDiameter(S.Cells[under]) * cell / 2f;
            // fingertip on the rim at 30 deg below the horizontal, so the hand runs to the right of the path, not down it
            Vector2 tip = pos + new Vector2(0.866f, 0.5f) * rad * 0.7f;
            handRt.anchoredPosition = new Vector2(tip.x, -tip.y);
            float alpha = fingerT > move ? 1f - (fingerT - move) / pause : Mathf.Clamp01(fingerT / 0.15f);
            handImg.color = new Color(1, 1, 1, 0.92f * alpha);
            // the reached coins lift over the region; the sumTag shows the running sum, then the coin it makes
            int reached = Mathf.Clamp(Mathf.FloorToInt(k2 + 0.5f) + 1, 1, n);
            bool changed = reached != ghostChain.Count;
            if (changed)
            {
                foreach (int c in ghostChain) if (views[c] != null) views[c].Ghost = false;
                ghostChain.Clear();
                for (int i = 0; i < reached; i++) { ghostChain.Add(fingerPath[i]); if (views[fingerPath[i]] != null) views[fingerPath[i]].Ghost = true; }
            }
            int sum = 0;
            for (int i = 0; i < reached; i++) sum += S.Cells[fingerPath[i]];
            bool done = reached == n && (sum == 5 || sum == 10 || sum == 25 || sum == GameConfig.Dollar);
            if (alpha <= 0.02f) { ghostTag.Hide(); ClearGhost(); return; }
            regionGroup.alpha = alpha;
            DrawRegion(ghostChain, sum, done, false);
            string coin = done ? (sum == GameConfig.Dollar ? "bill" : Theme.CoinId(sum)) : null;
            ghostTag.Set(done && sum == GameConfig.Dollar ? "$1" : sum + "¢", coin, Pal.Ink, done ? "valid" : "building");
            var gp = TagPoint(new List<int>(fingerPath), reached);
            ghostTag.PlaceAt(gp.x, gp.y, TagClamp);
            ghostTag.Alpha(alpha);
        }

        /// <summary>Selection / animation facts for window.__coinchain (browser checks).</summary>
        public void AppendState(System.Text.StringBuilder sb)
        {
            int fills = 0, edges = 0, links = 0, dimmed = 0, halos = 0;
            foreach (var f in regionFills) if (f.gameObject.activeSelf) fills++;
            foreach (var e in regionEdges) if (e.gameObject.activeSelf) edges++;
            // round 5: cells whose coin centre lies under the sum tag (should be none)
            var covered = new List<int>();
            var tagNow = sumTag.Active ? sumTag : (ghostTag != null && ghostTag.Active ? ghostTag : null);
            if (tagNow != null)
            {
                var tr = new Rect(tagNow.CentreFrame.x - tagNow.W / 2f, tagNow.CentreFrame.y - tagNow.HH / 2f, tagNow.W, tagNow.HH);
                for (int ci = 0; ci < views.Length; ci++)
                    if (views[ci] != null && !S.Topo.IsHole(ci) && tr.Contains(CellFrameRect(ci).center)) covered.Add(ci);
            }
            int rings = 0;
            foreach (var v in views) if (v != null && v.SelRing != null && v.SelRing.enabled) rings++;
            foreach (var img in root.GetComponentsInChildren<Image>(false))
            {
                string nm = img.gameObject.name;
                if (nm == "Link" || nm == "Piece" || nm.StartsWith("Lane") || nm.StartsWith("Seg") || nm.StartsWith("Trail")) links++;
            }
            sb.Append(",\"chain\":[").Append(string.Join(",", chain)).Append(']');
            sb.Append(",\"regionFills\":").Append(chain.Count > 0 ? fills : 0).Append(",\"regionEdges\":").Append(chain.Count > 0 ? edges : 0).Append(",\"selRings\":").Append(rings).Append(",\"tagCovers\":[").Append(string.Join(",", covered)).Append(']');
            sb.Append(",\"linkObjects\":").Append(links).Append(",\"dimmedCoins\":").Append(dimmed).Append(",\"halos\":").Append(halos);
            sb.Append(",\"offBoard\":").Append(offBoard ? "true" : "false");
            sb.Append(",\"tag\":\"").Append(sumTag.Active ? sumTag.Label : "").Append('"');
            sb.Append(",\"softCancels\":").Append(SoftCancels).Append(",\"offBoardCancels\":").Append(OffBoardCancels);
            sb.Append(",\"crateSlides\":").Append(CrateSlides).Append(",\"flipMerges\":").Append(FlipMerges).Append(",\"landedBars\":").Append(LandedBars).Append(",\"spinAbsorbs\":").Append(SpinAbsorbs);
            sb.Append(",\"guide\":").Append(fingerPath != null ? fingerPath.Length : 0);
            sb.Append(",\"coach\":{\"finger\":").Append(fingerPath != null && handRt != null && handRt.gameObject.activeSelf ? "true" : "false")
              .Append(",\"restrict\":").Append(Restrict ? "true" : "false").Append(",\"dim\":").Append(dimCount)
              .Append(",\"lit\":[").Append(string.Join(",", lit)).Append("],\"loops\":").Append(FingerLoops).Append(",\"shakes\":").Append(LitShakes)
              .Append(",\"rings\":").Append(guide.Count).Append('}');
        }

        /// <summary>Rects of board pieces for the layout comparison (frame pt).</summary>
        public Rect CellRectForCompare(int r, int c) { return CellFrameRect(r * cols + c); }
    }

    /// <summary>
    /// The sum sumTag (F.9, screens2 sumtag): tag_body 9-slice 40 pt tall, at least 64 wide, 12 pt padding, tag_pointer under
    /// it; numeral_m at 22 pt; valid: a 28 pt coin + text and a 2 pt valid_edge outline. Valid pop 1.12 -> 1 in 140 ms.
    /// </summary>
    public sealed class SumTag
    {
        public readonly RectTransform Root;
        readonly Image body, pointer, outline, outlinePointer, coin;
        readonly TextMeshProUGUI text;
        readonly CanvasGroup group;
        string lastState = "", lastText = "";
        public string Label = "";
        public bool Active => Root.gameObject.activeSelf;
        float w = 64f;
        /// <summary>Round 5: a compact pill, 30 pt tall, text only.</summary>
        const float H = 30f;
        public float K = 1f;
        public float Width => w;

        public SumTag(RectTransform parent)
        {
            Root = Ui.Rect("SumTag", parent);
            Root.anchorMin = Root.anchorMax = new Vector2(0, 1);
            Root.pivot = new Vector2(0.5f, 1f);
            group = Ui.Group(Root.gameObject);
            group.blocksRaycasts = false;
            var bi = Theme.I("tag_body");
            float k = H * Theme.Scale / (bi != null ? bi.BodyH : 91f);
            var shadowId = "tag_body__float";
            if (Theme.Has(shadowId))
            {
                var sh = Ui.Image("Shadow", Root, Theme.S(shadowId), Theme.C(Theme.Str("elevation.float.color", "navy")));
                sh.type = Image.Type.Sliced;
                sh.pixelsPerUnitMultiplier = Theme.I(shadowId).Ds / k;
                sh.name = "Shadow";
            }
            outline = Ui.Image("Outline", Root, Theme.S("tag_body"), Theme.C("valid_edge"));
            outline.type = Image.Type.Sliced;
            outline.pixelsPerUnitMultiplier = 1f / k;
            outlinePointer = Ui.Image("OutlinePointer", Root, Theme.S("tag_pointer"), Theme.C("valid_edge"));
            body = Ui.Image("Body", Root, Theme.S("tag_body"));
            body.type = Image.Type.Sliced;
            body.pixelsPerUnitMultiplier = 1f / k;
            pointer = Ui.Image("Pointer", Root, Theme.S("tag_pointer"));
            coin = Ui.Image("Coin", Root, null);
            coin.preserveAspect = true;
            var trt = Ui.Rect("Text", Root);
            var st = Theme.Type(Theme.Str("components.sum_tag.style", "numeral_m"), false);
            st.Size = 18; st.Line = 20;
            text = TextKit.Make(trt, st);
            text.alignment = TextAlignmentOptions.Midline;
            Root.gameObject.SetActive(false);
        }

        public void Hide() { if (Root.gameObject.activeSelf) Root.gameObject.SetActive(false); lastState = ""; lastText = ""; }

        public void Alpha(float a) { group.alpha = a; }

        /// <summary>Returns true when the state changed into a new valid coin (for the pop).</summary>
        public bool Set(string t, string coinSprite, Color col, string state)
        {
            bool changed = state != lastState || t != lastText;
            bool newValid = state == "valid" && changed;
            lastState = state;
            lastText = t;
            if (!Root.gameObject.activeSelf) { Root.gameObject.SetActive(true); group.alpha = 1f; }
            text.text = Ui.Tab(t);
            text.color = col;
            coinSprite = null;                       // round 5: text only
            float lw = TextKit.Width(t, new Theme.Style { Size = 18, Weight = 900 });
            float cw = 0f;
            const float minW = 44f, pad = 10f;
            w = Mathf.Max(minW, Mathf.Ceil((lw + 2 * pad) / 2f) * 2f);
            Root.sizeDelta = new Vector2(w, H);
            Size(body.rectTransform, 0, 0, w, H);
            var sh = Root.Find("Shadow") as RectTransform;
            var shi = Theme.I("tag_body__float");
            if (sh != null && shi != null)
            {
                var bi = Theme.I("tag_body");
                float ptpx = H / (bi != null ? bi.BodyH : 91f), pad2 = shi.Pad * ptpx;
                Size(sh, -pad2 + Theme.E("float").Dx, -pad2 + Theme.E("float").Dy, w + 2 * pad2, H + 2 * pad2);
            }
            float pw = 18f, ph = pw * 38f / 61f;
            Size(pointer.rectTransform, w / 2f - pw / 2f, H - 2f, pw, ph);
            bool valid = state == "valid";
            // round 5: a 2 pt border in the ring colour (gold building, green valid, coral over, grey off); no pointer
            outline.enabled = true;
            outline.color = Theme.C(valid ? "valid_edge" : state == "over" ? "coral_warn" : state == "off" ? "disabled" : "select_edge");
            outlinePointer.enabled = false;
            pointer.enabled = false;
            Size(outline.rectTransform, -2, -2, w + 4, H + 4);
            Size(outlinePointer.rectTransform, w / 2f - pw / 2f - 3f, H - 2f, pw + 6f, ph + 3f);
            float x0 = w / 2f - (lw + cw) / 2f;
            coin.enabled = coinSprite != null;
            if (coinSprite != null) { coin.sprite = Theme.S(coinSprite); Size(coin.rectTransform, x0, H / 2f - 14f, 28f, 28f); }
            var tr = text.rectTransform;
            tr.anchorMin = tr.anchorMax = new Vector2(0, 1);
            tr.pivot = new Vector2(0, 0.5f);
            tr.sizeDelta = new Vector2(lw + 20f, H);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            tr.anchoredPosition = new Vector2(x0 + cw, -H / 2f);
            return newValid;
        }

        static void Size(RectTransform r, float x, float y, float ww, float hh) { Ui.Place(r, x, y, ww, hh); }

        public void Pop()
        {
            var rt = Root;
            float kk = K;
            Tween.Run(0.14f, k => rt.localScale = Vector3.one * kk * Mathf.Lerp(1.12f, 1f, Ui.EaseOutCubic(k)), () => rt.localScale = Vector3.one * kk, rt);
        }

        /// <summary>Round 5: centre the pill on (x, y) frame pt, clamped inside a rect (the board frame).</summary>
        public void PlaceAt(float x, float y, Rect clamp)
        {
            float hw = (w + 4f) / 2f, hh = (H + 4f) / 2f;
            x = Mathf.Clamp(x, clamp.x + hw, clamp.xMax - hw);
            y = Mathf.Clamp(y, clamp.y + hh, clamp.yMax - hh);
            Root.localEulerAngles = Vector3.zero;
            Root.pivot = new Vector2(0.5f, 0.5f);
            Root.anchoredPosition = new Vector2(x, -y);
            if (!Tween.Busy(Root)) Root.localScale = Vector3.one * K;
            CentreFrame = new Vector2(x, y);
        }

        public Vector2 CentreFrame;
        public float W => w + 4f;
        public float HH => H + 4f;

        /// <summary>Place the tag with its pointer tip at (x, y) frame pt: above (tip at the bottom) or below (flipped).</summary>
        public void Place(float x, float y, bool below, float frameW) { PlaceDir(below ? 3 : 0, x, y, frameW); }

        /// <summary>Place the tag with its pointer tip at (x, y) frame pt. dir 0: the tag above the point (pointer down);
        /// 1: to its left (pointer right); 2: to its right (pointer left); 3: below it (pointer up). The tag scales by K
        /// round the tip, so the tip stays on the point.</summary>
        public void PlaceDir(int dir, float x, float y, float frameW)
        {
            float pw = 18f, ph = pw * 38f / 61f;
            float tx, ty;
            Root.localEulerAngles = Vector3.zero;
            if (dir == 0 || dir == 3)
            {
                bool below = dir == 3;
                float half = w * K / 2f;
                float cx = Mathf.Clamp(x, half + 4f, frameW - half - 4f);
                float offs = Mathf.Clamp((x - cx) / K, -w / 2f + 12f, w / 2f - 12f);
                pointer.rectTransform.localEulerAngles = outlinePointer.rectTransform.localEulerAngles = Vector3.zero;
                pointer.rectTransform.localScale = outlinePointer.rectTransform.localScale = new Vector3(1, below ? -1 : 1, 1);
                if (below)
                {
                    Size(pointer.rectTransform, w / 2f - pw / 2f + offs, -ph + 2f, pw, ph);
                    Size(outlinePointer.rectTransform, w / 2f - pw / 2f - 3f + offs, -ph - 1f, pw + 6f, ph + 3f);
                    tx = w / 2f + offs; ty = -ph + 2f;
                }
                else
                {
                    Size(pointer.rectTransform, w / 2f - pw / 2f + offs, H - 2f, pw, ph);
                    Size(outlinePointer.rectTransform, w / 2f - pw / 2f - 3f + offs, H - 2f, pw + 6f, ph + 3f);
                    tx = w / 2f + offs; ty = H - 2f + ph;
                }
            }
            else
            {
                bool left = dir == 1;      // the tag left of the point: its pointer on the right edge, pointing right
                float pcx = left ? w - 2f + ph / 2f : 2f - ph / 2f;
                pointer.rectTransform.localScale = outlinePointer.rectTransform.localScale = Vector3.one;
                Rot(pointer.rectTransform, pcx, H / 2f, pw, ph, left ? 90f : -90f);
                Rot(outlinePointer.rectTransform, pcx + (left ? 1.5f : -1.5f), H / 2f, pw + 6f, ph + 3f, left ? 90f : -90f);
                tx = left ? w - 2f + ph : 2f - ph; ty = H / 2f;
            }
            Root.pivot = new Vector2(tx / w, 1f - ty / H);
            Root.anchoredPosition = new Vector2(x, -y);
            if (!Tween.Busy(Root)) Root.localScale = Vector3.one * K;
        }

        static void Rot(RectTransform r, float cx, float cy, float ww, float hh, float deg)
        {
            Ui.PlaceCentre(r, cx, cy, ww, hh);
            r.localEulerAngles = new Vector3(0, 0, deg);
        }
    }
}
