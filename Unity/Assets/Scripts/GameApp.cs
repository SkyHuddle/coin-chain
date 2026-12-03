using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CoinChain.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CoinChain.Game
{
    /// <summary>
    /// Runtime bootstrap + app shell. Every screen is a screens2 layout (Resources/CoinChainUI/layout, built by
    /// <see cref="Layout"/>): gameplay (_play_base), home (_home_base), map (_map_base + scrolling street tiles) and the popups
    /// (pause, restart_confirm, settings, buy_wish, wishlist, daily, level_start, win, out_of_moves, freeplay) and overlays
    /// (goal_card, toast, tutorial). The app owns the GameState and the run bookkeeping (Free Play fuel, bests, undo,
    /// playtest log) and publishes window.__coinchain. Partial files: GameApp.Hud, GameApp.Campaign, GameApp.Home,
    /// GameApp.Tutorial.
    /// Units: pt. The frame is the phone column (the whole screen on a phone); 1 pt = 1 CSS px (devicePixelRatio device px),
    /// so a 390 x 844 phone is the screens2 "tall" profile and 360 x 640 the "compact" one.
    /// </summary>
    public sealed partial class GameApp : MonoBehaviour
    {
        /// <summary>Endless = Free Play; Run40 = the Lab's seeded 40-move run; Level = campaign levels and the Daily Deal.</summary>
        public enum Mode { Endless, Run40, Daily, Level }
        string screenName = "home";

        const int EndlessStartMoves = 20, RunMoves = 40, RelaxedMoves = 9999;
        public const string Version = "1.0.0-newlook";

        public RuleSettings Settings;
        public GameConfig Cfg;
        public GameState State;
        public MoveEnumerator En;
        public Sfx Sfx;
        public readonly RunLog Log = new RunLog();
        public int DeadBoards;
        readonly MoveTrace trace = new MoveTrace();

        Mode mode;
        ulong seed;
        bool seedFixed, debugRun;
        string debugKind = "";
        int movesLeft, displayMoves, bars, maxStreak;
        bool runOver, pendingBar, inGame, newBestLast;
        float displayBank;
        long bestOverride = -1;
        GameState undoState;
        int undoMovesLeft, undoBars, undoMaxStreak;
        bool undoAvailable, undoWasBar;
        float lastSettleTime;
        RuleSettings runRules;
        string demoState = "";
        int confettiBursts, lastMult;
        long runOverBest = -1;
        int changeCents, undoChange, mergeFloats, lastGain;
        float changeShown;
        bool relaxedRun;
        int haptics;

        // ui roots
        Canvas canvas;
        CanvasScaler scaler;
        RectTransform canvasRt, frame, viewLayer, overlayLayer, popupLayer, fxLayer, topLayer;
        Image pageBg;
        BoardView board;
        readonly LayoutCtx ctx = new LayoutCtx();
        readonly List<Layout> layouts = new List<Layout>();
        Vector2Int lastScreen;
        Rect lastSafe;
        float publishAt, dpr = 1f;
        public float FrameW => ctx.W;
        public float FrameH => ctx.H;
        public LayoutCtx Ctx => ctx;

        // popups
        Popup pausePop, settingsPop, labPop, overPop, logPop, confirmPop, infoPop;
        Action confirmAction;
        readonly Dictionary<string, TextMeshProUGUI> settingValues = new Dictionary<string, TextMeshProUGUI>();
        readonly Dictionary<string, Func<string>> settingGetters = new Dictionary<string, Func<string>>();
        readonly List<UiToggle> toggles = new List<UiToggle>();
        TMP_InputField seedField;
        RectTransform labRows;
        RuleSettings settingsBefore;
        readonly List<Popup> popups = new List<Popup>();

        public bool CanPlay => inGame && !runOver && !AnyPopup && !winSeq;
        bool AnyPopup { get { foreach (var p in popups) if (p.Open) return true; return CampaignOverlay; } }

        /// <summary>A popup: a layout (scrim + card + its content) on the popup layer. Root is the layout root; Card the
        /// popup card (or sheet); Tab its title tab.</summary>
        sealed class Popup
        {
            public string Name;
            public Layout L;
            public RectTransform Root => L.Root;
            public LNode Card, Tab, Scrim;
            public CanvasGroup Group, CardGroup;
            public bool Open => Root.gameObject.activeSelf && !closing;
            public bool closing;
            public float ScrimAlpha = 0.5f;
        }

        // ================================================================== bootstrap

        void Awake()
        {
            Application.targetFrameRate = 60;
            Input.simulateMouseWithTouches = false;
            Input.multiTouchEnabled = true;
            Theme.Load();
            Art.Init();
            Campaign.Load();
            Progress.Load();
            Settings = RuleSettings.Load();
            if (WebBridge.Param("mute") == "1") Settings.Sound = false;
            if (WebBridge.Param("reducemotion") == "1") Settings.ReduceMotion = true;
            Motion.Reduce = Settings.ReduceMotion;
            Sfx = new GameObject("Sfx").AddComponent<Sfx>();
            Sfx.Muted = !Settings.Sound;
            InitDigits();

            var cam = new GameObject("Main Camera").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Theme.C("sky");
            cam.cullingMask = 0;
            cam.orthographic = true;
            cam.gameObject.AddComponent<AudioListener>();
            if (FindAnyObjectByType<EventSystem>() == null) new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            var cgo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = cgo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.pixelPerfect = false;
            scaler = cgo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.referencePixelsPerUnit = 100;
            canvasRt = (RectTransform)cgo.transform;

            pageBg = Ui.Image("Page", canvasRt, Art.White, Theme.C("sky"));
            Ui.Stretch(pageBg.rectTransform);
            frame = Ui.Rect("Frame", canvasRt);
            frame.anchorMin = frame.anchorMax = new Vector2(0.5f, 0.5f);
            frame.pivot = new Vector2(0.5f, 0.5f);
            frame.gameObject.AddComponent<RectMask2D>();
            ComputeCtx();
            viewLayer = Ui.Stretch(Ui.Rect("Views", frame));
            overlayLayer = Ui.Stretch(Ui.Rect("Overlays", frame));
            fxLayer = Ui.Stretch(Ui.Rect("Fx", frame));
            popupLayer = Ui.Stretch(Ui.Rect("Popups", frame));
            topLayer = Ui.Stretch(Ui.Rect("Top", frame));
            foreach (var l in new[] { viewLayer, overlayLayer, fxLayer, popupLayer, topLayer }) LayoutRoots.Map[l] = new Rect(0, 0, ctx.W, ctx.H);

            BuildHome();
            BuildGame();
            BuildMap();
            BuildGoalCard();
            BuildTutorialOverlay();
            BuildPause();
            BuildSettings();
            BuildLab();
            BuildOver();
            BuildLog();
            BuildConfirm();
            BuildInfo();
            BuildCampaignPopups();
            BuildWishList();
            BuildToast();
            gameRoot.gameObject.SetActive(false);
            UpdateLayout(true);
        }

        /// <summary>Tabular figures: the widest Nunito Black digit, in em.</summary>
        void InitDigits()
        {
            var f = Theme.Font(900);
            if (f == null) return;
            float mx = 0f;
            for (char c = '0'; c <= '9'; c++)
            {
                TMP_Character ch;
                if (f.characterLookupTable.TryGetValue(c, out ch)) mx = Mathf.Max(mx, ch.glyph.metrics.horizontalAdvance);
            }
            if (mx > 0f) Ui.DigitEm = (mx / f.faceInfo.pointSize).ToString("0.###", CultureInfo.InvariantCulture);
        }

        Layout NewLayout(string screen, RectTransform parent, bool includes)
        {
            var l = new Layout(screen, parent, ctx, includes);
            layouts.Add(l);
            l.OnClick = OnLayoutClick;
            return l;
        }

        /// <summary>Clicks on layout elements without their own handler (by id).</summary>
        void OnLayoutClick(LNode n) { }

        void Start()
        {
            string seedParam = WebBridge.Param("seed");
            if (!string.IsNullOrEmpty(seedParam) && seedField != null) seedField.text = seedParam;
            debugKind = (WebBridge.Param("debug") ?? "").ToLowerInvariant();
            string auto = (WebBridge.Param("autostart") ?? "").ToLowerInvariant();
            if (WebBridge.Param("resetprogress") == "1") Progress.Reset();
            string v1 = WebBridge.Param("v1save");
            if (!string.IsNullOrEmpty(v1)) Progress.InjectV1(v1);
            if (WebBridge.Param("unlockall") == "1") Progress.UnlockAll();
            if (WebBridge.Param("savings") != null) { long c; if (long.TryParse(WebBridge.Param("savings"), out c)) Progress.Earn(c - Progress.Savings); }
            string scene = WebBridge.Param("scene");
            if (!string.IsNullOrEmpty(scene)) { StartCoroutine(StartScene(scene.ToLowerInvariant())); return; }
            if (debugKind == "frame") { StartDebugFrame(); return; }
            int lv;
            if (int.TryParse(WebBridge.Param("level") ?? "", out lv) && lv > 0) { StartLevel(lv, false); Publish(); return; }
            int ap;
            if (int.TryParse(WebBridge.Param("autoplay") ?? "", out ap) && ap > 0)
            {
                int from = 1, to = Campaign.Count;
                float speed = 8f;
                int.TryParse(WebBridge.Param("from") ?? "1", out from);
                if (!int.TryParse(WebBridge.Param("to") ?? "", out to)) to = Campaign.Count;
                float.TryParse(WebBridge.Param("speed") ?? "8", NumberStyles.Float, CultureInfo.InvariantCulture, out speed);
                ShowHome(false);
                StartCoroutine(Autoplay(Mathf.Max(1, from), Mathf.Min(Campaign.Count, to), Mathf.Clamp(speed, 1f, 20f)));
                return;
            }
            string scr = (WebBridge.Param("screen") ?? "").ToLowerInvariant();
            if (auto.Length > 0)
            {
                ShowHome(false);
                if (auto.StartsWith("daily")) StartDaily();
                else StartRun(auto.Contains("40") || auto.StartsWith("run") ? Mode.Run40 : Mode.Endless);
                if (WebBridge.Param("demo") == "1") StartCoroutine(Demo(null, 3f));
            }
            else if (scr == "map") { ShowHome(false); ShowMap(); }
            else if (scr == "wishlist") { ShowHome(false); OpenWishList(CurrentPlace()); }
            else if (scr == "freeplay") { ShowHome(false); OpenFreePlayPopup(); }
            else if (!Progress.HomeSeen && debugKind != "framehome")
            {
                // first session (uiux-audit D.1): no home before the first wish; launch goes straight into the next level
                homeRoot.gameObject.SetActive(false);
                StartLevel(Progress.NextLevel(), false);
            }
            else ShowHome(false);
            Publish();
        }

        // ================================================================== screen size, safe area, profile

        void LateUpdate()
        {
            UpdateLayout(false);
            UpdateToast();
            if (State != null && inGame)
            {
                float target = State.Banked;
                if (displayBank < target && !pendingBar)
                {
                    displayBank = Mathf.Min(target, displayBank + Mathf.Max(60f, (target - displayBank) * 4f) * Time.deltaTime);
                    RefreshJar();
                }
            }
            UpdateGoalCard();
            UpdateTutorial();
            // round 3: a tall popup card (pause, win, lose) hides the whole board, whose edges would otherwise show as bars
            // beside the card; a small one (restart confirm) leaves the board visible under the scrim
            if (board != null && gameL != null)
            {
                bool hide = false;
                float bh = gameL["board"].R.height;
                foreach (var p in popups)
                    if (p.Root.gameObject.activeSelf && (p.Card == null || p.Card.R.height >= 0.65f * bh)) { hide = true; break; }
                board.SetFrameVisible(!hide);
            }
            if (Time.unscaledTime >= publishAt) { publishAt = Time.unscaledTime + 0.5f; Publish(); }
        }

        /// <summary>Canvas in pt: 1 pt = devicePixelRatio device px (CSS px). Phones use the whole screen; wide windows show a
        /// phone column. Safe area from CSS env(safe-area-inset-*) or ?safe=top,bottom (pt), e.g. ?safe=47,34 to reproduce
        /// the screens2 "tall" reference (iPhone) and ?safe=24,0 for "compact".</summary>
        void ComputeCtx()
        {
            float W = Mathf.Max(1, Screen.width), H = Mathf.Max(1, Screen.height);
            dpr = Mathf.Clamp(WebBridge.DevicePixelRatio(), 1f, 4f);
            float k = dpr;
            float wpt = W / k, hpt = H / k;
            // very large windows (desktop): keep the phone column near the reference height
            if (hpt > 960f) { k = H / 960f; wpt = W / k; hpt = H / k; }
            float colW = wpt;
            if (wpt / hpt > 0.75f) colW = Mathf.Min(wpt, hpt * 0.5f);          // desktop / landscape: a phone column
            if (colW < 320f) { k *= colW / 320f; wpt = W / k; hpt = H / k; colW = Mathf.Min(wpt, 320f); }
            scaler.scaleFactor = k;
            ctx.W = Mathf.Round(colW * 100f) / 100f;
            ctx.H = Mathf.Round(hpt * 100f) / 100f;
            ctx.Compact = ctx.H / ctx.W < 1.9f;
            CoinChain.Game.Layout.CurrentCompact = ctx.Compact;
            float top = 0, bottom = 0, left = 0, right = 0;
            string sp = WebBridge.Param("safe");
            if (!string.IsNullOrEmpty(sp))
            {
                var p = sp.Split(',');
                float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out top);
                if (p.Length > 1) float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out bottom);
            }
            else
            {
                var ins = WebBridge.SafeInsets();
                top = ins[0]; right = ins[1]; bottom = ins[2]; left = ins[3];
                var sa = Screen.safeArea;
                if (sa.width > 0 && sa.height > 0 && (sa.width < W - 1 || sa.height < H - 1))
                {
                    top = Mathf.Max(top, (H - sa.yMax) / k); bottom = Mathf.Max(bottom, sa.y / k);
                }
                if (colW < wpt) { left = right = 0; }
            }
            ctx.Safe = new Rect(left, top, ctx.W - left - right, ctx.H - top - bottom);
            frame.sizeDelta = new Vector2(ctx.W, ctx.H);
            frame.anchoredPosition = Vector2.zero;
        }

        void UpdateLayout(bool force)
        {
            var scr = new Vector2Int(Screen.width, Screen.height);
            Rect safe = Screen.safeArea;
            if (!force && scr == lastScreen && safe == lastSafe) return;
            lastScreen = scr;
            lastSafe = safe;
            ComputeCtx();
            foreach (var l in new[] { viewLayer, overlayLayer, fxLayer, popupLayer, topLayer }) if (l != null) LayoutRoots.Map[l] = new Rect(0, 0, ctx.W, ctx.H);
            RelayoutAll();
        }

        void RelayoutAll()
        {
            if (gameL != null && State != null) PlaceBoard();
            foreach (var l in layouts) l.Relayout();
            if (homeL != null) RefreshPlaceItems();
            if (mapRoot != null && mapRoot.gameObject.activeSelf) RebuildMap();
            if (gameL != null && State != null && inGame) { RefreshHud(false); board.Rebuild(false); }
        }

        /// <summary>Frame point (pt, y down) of a point in a RectTransform given in normalised rect coordinates.</summary>
        public Vector2 FramePointOf(RectTransform rt, Vector2 norm)
        {
            var c = new Vector3[4];
            rt.GetWorldCorners(c);
            Vector3 w = Vector3.Lerp(Vector3.Lerp(c[1], c[2], norm.x), Vector3.Lerp(c[0], c[3], norm.x), norm.y);
            Vector3 l = frame.InverseTransformPoint(w);
            return new Vector2(l.x + ctx.W / 2f, ctx.H / 2f - l.y);
        }

        // ================================================================== popups (F.6 / G.4)

        Popup MakePopup(string name, string layout, Action<Popup> setup = null)
        {
            var p = new Popup { Name = name };
            p.L = NewLayout(layout, popupLayer, false);
            p.L.Root.name = name;
            p.Card = p.L["card"] ?? p.L["sheet"];
            p.Tab = p.L["tab"];
            p.Scrim = p.L["scrim"];
            if (p.Scrim != null && p.Scrim.Img != null) p.ScrimAlpha = p.Scrim.Img.color.a;
            // over home the green Level button glowed through the 50% scrim (owner review): 62% there
            if (p.Scrim != null && p.L["level_btn"] != null) p.ScrimAlpha = 0.62f;
            p.Group = Ui.Group(p.L.Root.gameObject);
            if (p.Card != null) p.CardGroup = Ui.Group(p.Card.Rt.gameObject);
            var close = p.L["close"];
            if (close != null) { close.Rt.name = "Close"; if (close.Button != null) close.Button.OnClick = () => ShowPopup(p, false); }
            setup?.Invoke(p);
            p.L.Root.gameObject.SetActive(false);
            popups.Add(p);
            return p;
        }

        /// <summary>Open: scrim fades in 200 ms, the card scales 0.85 -> 1.04 -> 1 over 320 ms (back-out), the title tab lands
        /// 60 ms after it, rotating -4 -> -1.5 deg. Close: card to 0.96 and fade, 160 ms. Reduce motion: fades only.</summary>
        void ShowPopup(Popup p, bool show)
        {
            var root = p.Root;
            var card = p.Card != null ? p.Card.Rt : null;
            var tab = p.Tab != null ? p.Tab.Rt : null;
            var scrim = p.Scrim != null ? p.Scrim.Img : null;
            Tween.Kill(p);
            if (show)
            {
                p.closing = false;
                root.gameObject.SetActive(true);
                root.SetAsLastSibling();
                p.Group.alpha = 1f;
                p.Group.blocksRaycasts = true;
                if (scrim != null) scrim.color = Pal.A(scrim.color, 0f);
                if (p.CardGroup != null) p.CardGroup.alpha = 0f;
                float tabRot = p.Tab != null ? -p.Tab.F("rotate") : 0f;
                Tween.Run(Motion.D(0.32f), k =>
                {
                    float t = k * 0.32f;
                    if (scrim != null) scrim.color = Pal.A(scrim.color, p.ScrimAlpha * Mathf.Clamp01(t / 0.2f));
                    if (p.CardGroup != null) p.CardGroup.alpha = Mathf.Clamp01(t / 0.12f);
                    if (card != null && !Motion.Reduce)
                        card.localScale = Vector3.one * (k < 0.6f ? Mathf.Lerp(0.85f, 1.04f, Ui.EaseOutCubic(k / 0.6f)) : Mathf.Lerp(1.04f, 1f, Ui.EaseInOutCubic((k - 0.6f) / 0.4f)));
                    if (tab != null && !Motion.Reduce)
                    {
                        float tk = Mathf.Clamp01((t - 0.06f) / 0.22f);
                        tab.localEulerAngles = new Vector3(0, 0, Mathf.LerpUnclamped(tabRot + 2.5f, tabRot, Ui.EaseOutBack(tk, 1.4f)));
                        tab.localScale = Vector3.one * Mathf.Lerp(1.08f, 1f, Ui.EaseOutCubic(tk));
                    }
                }, () =>
                {
                    if (scrim != null) scrim.color = Pal.A(scrim.color, p.ScrimAlpha);
                    if (p.CardGroup != null) p.CardGroup.alpha = 1f;
                    if (card != null) card.localScale = Vector3.one;
                    if (tab != null) { tab.localEulerAngles = new Vector3(0, 0, tabRot); tab.localScale = Vector3.one; }
                }, p);
            }
            else
            {
                p.closing = true;
                p.Group.blocksRaycasts = false;
                Tween.Run(Motion.D(0.16f), k =>
                {
                    p.Group.alpha = 1f - Ui.EaseInCubic(k);
                    if (card != null && !Motion.Reduce) card.localScale = Vector3.one * Mathf.Lerp(1f, 0.96f, k);
                }, () => { p.closing = false; root.gameObject.SetActive(false); p.Group.alpha = 1f; p.Group.blocksRaycasts = true; if (card != null) card.localScale = Vector3.one; }, p);
            }
            Publish();
        }

        void HidePopupNow(Popup p)
        {
            if (p == null) return;
            Tween.Kill(p);
            p.closing = false;
            p.Root.gameObject.SetActive(false);
            p.Group.alpha = 1f;
            p.Group.blocksRaycasts = true;
            if (p.Card != null) p.Card.Rt.localScale = Vector3.one;
            if (p.CardGroup != null) p.CardGroup.alpha = 1f;
            if (p.Scrim != null && p.Scrim.Img != null) p.Scrim.Img.color = Pal.A(p.Scrim.Img.color, p.ScrimAlpha);
        }

        /// <summary>Set a popup's title and widen its paper tab to fit (at least the designed 220 pt, 24 pt each side).</summary>
        void Title(Layout L, string text, string tab = "tab", string label = "tab_title")
        {
            L.Text(label, text);
            var n = L[tab];
            if (n == null) return;
            float w = TextKit.Width(text, Theme.Type("title", ctx.Compact)) + 48f;
            float min = Theme.Num("components.popup.title_tab.w", 220f);
            L.Patch(tab, "w", w > min ? (object)(double)Mathf.Ceil(w) : null);
            L.Relayout();
        }

        /// <summary>Wire a layout button by id: rename its object (the browser checks tap by name) and set its click.</summary>
        static UiButton Wire(Layout l, string id, string objectName, Action onClick)
        {
            var n = l[id];
            if (n == null) { Debug.LogWarning("CoinChain: no element " + id + " in " + l.Name); return null; }
            if (objectName != null) n.Rt.name = objectName;
            if (n.Button == null)
            {
                var b = n.Rt.gameObject.AddComponent<UiButton>();
                b.Bg = n.Img;
                b.PressScale = 0.96f;
                n.Button = b;
                var hit = Ui.Image("Hit", n.Rt, Art.White, new Color(1, 1, 1, 0), true);
                var r = hit.rectTransform;
                r.anchorMin = r.anchorMax = new Vector2(.5f, .5f);
                r.sizeDelta = new Vector2(Mathf.Max(44f, n.R.width), Mathf.Max(44f, n.R.height));
                r.SetAsFirstSibling();
            }
            n.Button.OnClick = onClick;
            return n.Button;
        }

        void BuildConfirm()
        {
            confirmPop = MakePopup("Confirm", "restart_confirm", p =>
            {
                Wire(p.L, "confirm", "ConfirmOk", () => { ShowPopup(confirmPop, false); confirmAction?.Invoke(); });
                Wire(p.L, "cancel", "ConfirmCancel", () => ShowPopup(confirmPop, false));
            });
        }

        /// <summary>Confirm (E.8): title "&lt;Action&gt;?", one line, the action as the primary and Cancel as text.</summary>
        void Confirm(string title, string text, string okLabel, Action ok)
        {
            Title(confirmPop.L, title);
            confirmPop.L.Text("msg", text);
            confirmPop.L.Text("confirm", okLabel);
            confirmAction = ok;
            ShowPopup(confirmPop, true);
        }

        void BuildInfo()
        {
            infoPop = MakePopup("Info", "info", p => Wire(p.L, "ok", "InfoOk", () => ShowPopup(infoPop, false)));
        }

        void ShowInfo(string title, string text)
        {
            Title(infoPop.L, title);
            infoPop.L.Text("body", text);
            ShowPopup(infoPop, true);
        }

        // ================================================================== Lab (developer settings; 5 taps on the version)

        LNode LabText(string id, string text, float y, string style, string color = null)
        {
            var e = new Dictionary<string, object> { { "id", id }, { "type", "text" }, { "text", text }, { "style", style }, { "anchor", "tl" }, { "insetx", new List<object> { 0.0, 140.0 } }, { "y", (double)y }, { "h", 44.0 }, { "align", "left" } };
            if (color != null) e["color"] = color;
            return labPop.L.Add(e, labPop.L["rows"]);
        }

        UiButton LabButton(string id, string label, float x, float y, float w, Action onClick, string variant = "neutral")
        {
            var e = new Dictionary<string, object> { { "id", id }, { "type", "button" }, { "variant", variant }, { "size", "S" }, { "label", label }, { "style", "body_l" }, { "anchor", "tl" }, { "x", (double)x }, { "y", (double)y }, { "w", (double)w } };
            var n = labPop.L.Add(e, labPop.L["rows"]);
            n.Rt.name = id;
            n.Button.OnClick = onClick;
            return n.Button;
        }

        void LabRow(ref float y, string key, string label, Func<string> value, Action cycle)
        {
            LabText("l_" + key, label, y, "body_l");
            var b = LabButton(key, value(), labPop.L["rows"].R.width - 132f, y, 132f, null);
            settingValues[key] = b.Label;
            settingGetters[key] = value;
            b.OnClick = () => { cycle(); RefreshLab(); };
            y += 52;
        }

        void LabSection(ref float y, string title, string note)
        {
            y += 8;
            LabText("s_" + y, title, y, "caption", "ink_muted");
            y += 30;
            if (note != null) { LabText("n_" + y, note, y - 8, "caption", "ink_muted"); y += 26; }
        }

        void BuildLab()
        {
            labPop = MakePopup("Lab", "lab", p => Wire(p.L, "done", "LabDone", CloseLab));
            var view = labPop.L["view"].Rt;
            view.gameObject.AddComponent<RectMask2D>();
            var hit = view.gameObject.AddComponent<Image>();
            hit.color = new Color(1, 1, 1, 0);
            labRows = labPop.L["rows"].Rt;
            var sr = view.gameObject.AddComponent<ScrollRect>();
            sr.viewport = view;
            sr.content = labRows;
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Elastic;
            sr.scrollSensitivity = 24;
            float y = 0;
            float w = labPop.L["rows"].R.width;
            LabSection(ref y, "Rule switches (development)", "Changing a rule starts a new run.");
            LabRow(ref y, "cap", "Chain cap", () => RuleSettings.CapName(Settings.ChainCap), () => Settings.ChainCap = RuleSettings.Cycle(RuleSettings.ChainCaps, Settings.ChainCap));
            LabRow(ref y, "bar", "Dollar rule", () => Settings.Bar == 1 ? "four 25s" : "any 100", () => Settings.Bar = 1 - Settings.Bar);
            LabRow(ref y, "payout", "Streak pay", () => RuleSettings.PayoutName(Settings.Payout), () => Settings.Payout = (Settings.Payout + 1) % 3);
            LabRow(ref y, "variant", "Variant", () => Settings.IsCompound ? "C Streak" : "A Classic", () => Settings.Variant = RuleSettings.Cycle(RuleSettings.Variants, Settings.Variant));
            LabRow(ref y, "weights", "Refill", () => RuleSettings.WeightName(Settings.Weights), () => Settings.Weights = RuleSettings.Cycle(RuleSettings.WeightOrder, Settings.Weights));
            LabRow(ref y, "fuel", "Moves per $1", () => "+" + Settings.FuelPerBar, () => Settings.FuelPerBar = RuleSettings.Cycle(RuleSettings.Fuels, Settings.FuelPerBar));
            LabButton("Preset", "Preset: Long chains", 0, y, w, () => { Settings.ApplyLongChainsPreset(); RefreshLab(); });
            y += 52;
            LabButton("Defaults", "Reset rules to defaults", 0, y, w, () => { bool snd = Settings.Sound, rm = Settings.ReduceMotion, rx = Settings.Relaxed, mu = Settings.Music, vb = Settings.Vibration; Settings = new RuleSettings { Sound = snd, ReduceMotion = rm, Relaxed = rx, Music = mu, Vibration = vb }; RefreshLab(); });
            y += 52;
            LabSection(ref y, "Seeded 40-move run", "Same seed + same rules = same board.");
            var field = LabButton("Seed", "", 0, y, 150, null);
            seedField = MakeInput((RectTransform)field.transform, 150, 44, "seed");
            LabButton("StartSeeded", "Start run", 162, y, w - 162, () => { HideAllPopups(); StartRun(Mode.Run40); });
            y += 52;
            LabSection(ref y, "Playtest log", null);
            LabButton("CopyLog", "Copy log", 0, y, (w - 12) / 2f, CopyLog);
            LabButton("ViewLog", "View log", (w + 12) / 2f, y, (w - 12) / 2f, OpenLog);
            y += 52;
            LabSection(ref y, "Campaign", null);
            LabButton("UnlockAll", "Unlock all", 0, y, (w - 12) / 2f, () =>
            {
                Progress.UnlockAll();
                Toast("All 60 levels unlocked", 1.4f);
                RefreshHome();
                Publish();
            });
            LabButton("ResetProgress", "Reset progress", (w + 12) / 2f, y, (w - 12) / 2f, () =>
                Confirm("Reset?", "Savings, wishes and levels are cleared.", "Reset", () =>
                {
                    Progress.Reset();
                    Toast("Progress reset", 1.4f);
                    RefreshHome();
                    Publish();
                }));
            y += 60;
            labPop.L.Patch("rows", "h", (double)y);
            labPop.L.Relayout();
        }

        TMP_InputField MakeInput(RectTransform parent, float w, float h, string placeholder)
        {
            var go = parent.gameObject;
            var area = Ui.Place(Ui.Rect("TextArea", parent), 14, 0, w - 28, h);
            area.anchorMin = area.anchorMax = new Vector2(0, 1);
            area.gameObject.AddComponent<RectMask2D>();
            var st = Theme.Type("body_l", ctx.Compact);
            var phRt = Ui.Stretch(Ui.Rect("Placeholder", area));
            var ph = TextKit.Make(phRt, st);
            ph.text = placeholder; ph.color = Pal.Muted; ph.alignment = TextAlignmentOptions.MidlineLeft;
            var txRt = Ui.Stretch(Ui.Rect("Text", area));
            var tx = TextKit.Make(txRt, st);
            tx.alignment = TextAlignmentOptions.MidlineLeft;
            var f = go.AddComponent<TMP_InputField>();
            f.textViewport = area;
            f.textComponent = tx;
            f.placeholder = ph;
            f.fontAsset = Theme.Font(800);
            f.pointSize = st.Size;
            f.characterLimit = 18;
            f.contentType = TMP_InputField.ContentType.Standard;
            f.lineType = TMP_InputField.LineType.SingleLine;
            f.caretColor = Pal.Ink;
            f.selectionColor = Pal.A(Pal.Ink, 0.25f);
            return f;
        }

        void OpenLab()
        {
            settingsBefore = Settings.Clone();
            RefreshLab();
            HidePopupNow(settingsPop);
            ShowPopup(labPop, true);
        }

        void RefreshLab()
        {
            foreach (var kv in settingGetters) { settingValues[kv.Key].text = kv.Value(); }
            Settings.Save();
            labPop.L.Relayout();
        }

        void CloseLab()
        {
            Settings.Save();
            ShowPopup(labPop, false);
            bool changed = settingsBefore != null && !Settings.SameRules(settingsBefore);
            if (inGame && changed && (mode == Mode.Endless || mode == Mode.Run40))
            {
                StartRun(mode);
                Toast("New rules - new run", 1.4f);
            }
            if (!inGame) RefreshHome();
        }

        void BuildOver()
        {
            overPop = MakePopup("Over", "runover", p =>
            {
                Wire(p.L, "again", "Again", () => { ShowPopup(overPop, false); Restart(); });
                Wire(p.L, "home", "OverHome", () => { ShowPopup(overPop, false); ShowHome(true); });
                Wire(p.L, "copy", "Copy", CopyLog);
            });
        }

        void BuildLog()
        {
            logPop = MakePopup("Log", "log", p =>
            {
                Wire(p.L, "copy", "LogCopy", CopyLog);
                Wire(p.L, "close_btn", "LogClose", () => ShowPopup(logPop, false));
            });
            var view = logPop.L["view"].Rt;
            view.gameObject.AddComponent<RectMask2D>();
            var hit = view.gameObject.AddComponent<Image>();
            hit.color = new Color(1, 1, 1, 0);
            var content = Ui.Place(Ui.Rect("Text", view), 0, 0, logPop.L["view"].R.width, 2000);
            logText = TextKit.Make(content, Theme.Type("caption", false));
            logText.textWrappingMode = TextWrappingModes.Normal;
            logText.alignment = TextAlignmentOptions.TopLeft;
            logText.richText = false;
            var sr = view.gameObject.AddComponent<ScrollRect>();
            sr.viewport = view;
            sr.content = content;
            sr.horizontal = false;
            sr.scrollSensitivity = 30;
        }

        TextMeshProUGUI logText;

        void HideAllPopups()
        {
            foreach (var p in popups) HidePopupNow(p);
            HideCampaignOverlays();
        }

        // ================================================================== navigation

        void Fade(CanvasGroup show, CanvasGroup hide)
        {
            show.gameObject.SetActive(true);
            show.blocksRaycasts = true;
            hide.blocksRaycasts = false;
            var sr = (RectTransform)show.transform;
            // F.24 paper slide: the new screen slides up 24 pt while fading in; the old one fades out
            Tween.Run(Motion.D(0.26f), k =>
            {
                show.alpha = Ui.EaseOutCubic(k);
                hide.alpha = 1f - Ui.EaseOutCubic(Mathf.Clamp01(k / 0.7f));
                if (!Motion.Reduce) sr.anchoredPosition = new Vector2(0, -24f * (1f - Ui.EaseOutCubic(k)));
            }, () => { hide.gameObject.SetActive(false); show.alpha = 1f; sr.anchoredPosition = Vector2.zero; }, "screens");
        }

        void FadeTo(CanvasGroup show)
        {
            CanvasGroup hide = null;
            foreach (var g in new[] { homeGroup, gameGroup, mapGroup }) if (g != null && g != show && g.gameObject.activeSelf) hide = g;
            if (hide == null) { show.gameObject.SetActive(true); show.alpha = 1f; show.blocksRaycasts = true; return; }
            foreach (var g in new[] { homeGroup, gameGroup, mapGroup }) if (g != null && g != show && g != hide) g.gameObject.SetActive(false);
            Fade(show, hide);
        }

        /// <summary>A Free Play run left via Home (not over, at least one move): kept in memory so the Free Play popup can
        /// offer "Resume run".</summary>
        bool runSuspended;

        void ResumeRun()
        {
            if (!runSuspended || State == null) { StartRun(Mode.Endless); return; }
            runSuspended = false;
            HideAllPopups();
            inGame = true;
            FadeTo(gameGroup);
            fxLayer.gameObject.SetActive(true);
            PlaceBoard();
            board.Rebuild(true);
            lastSettleTime = Time.realtimeSinceStartup;
            ConfigureHud();
            RefreshHud(false);
            screenName = "game";
            TrimBackgrounds();
            Publish();
        }

        void ShowHome(bool animate)
        {
            if (inGame && mode == Mode.Endless && !runOver && State != null && State.MovesPlayed > 0 && !SceneMode) runSuspended = true;
            if (inGame) LeaveGame();
            inGame = false;
            board.CancelChain();
            HideAllPopups();
            if (animate) FadeTo(homeGroup);
            else
            {
                homeRoot.gameObject.SetActive(true); homeGroup.alpha = 1f; homeGroup.blocksRaycasts = true;
                foreach (var g in new[] { gameGroup, mapGroup }) if (g != null) g.gameObject.SetActive(false);
            }
            fxLayer.gameObject.SetActive(false);
            screenName = "home";
            Progress.HomeSeen = true;
            RefreshHome();
            TrimBackgrounds();
            Publish();
        }

        /// <summary>Keep only the backgrounds the current screen shows decoded (each is 1179 x 2556; phones have little GPU
        /// memory) and re-bind the shown screen's background after a trim.</summary>
        void TrimBackgrounds()
        {
            var keep = new List<string>();
            if (inGame) keep.Add("bg_play");
            else if (mapRoot != null && mapRoot.gameObject.activeSelf) keep.AddRange(Theme.MapTiles);
            else keep.Add(PlaceBg(CurrentPlace()));
            if (homeL != null && homeL["bg"] != null && homeL["bg"].SpriteId != null && !inGame && homeRoot.gameObject.activeSelf) keep.Add(homeL["bg"].SpriteId);
            foreach (var l in layouts)
                foreach (var n in l.Nodes.Values)
                    if (n.Raw != null && n.SpriteId != null && n.Raw.texture == null && keep.Contains(n.SpriteId) && l.Root.gameObject.activeInHierarchy) { l.Relayout(); break; }
            if (trimRoutine != null) StopCoroutine(trimRoutine);
            trimRoutine = StartCoroutine(TrimLater(keep));
        }

        Coroutine trimRoutine;

        /// <summary>Free the others once the screen cross-fade (260 ms) is over.</summary>
        IEnumerator TrimLater(List<string> keep)
        {
            yield return new WaitForSecondsRealtime(0.4f);
            Theme.TrimBackgrounds(keep);
            trimRoutine = null;
        }

        void LeaveGame()
        {
            inGame = false;
            board.CancelChain();
            board.HideGuide();
            EndTutorial();
            fxLayer.gameObject.SetActive(false);
            HideAllPopups();
            HideGoalCard(true);
            if (endRoutine != null) { StopCoroutine(endRoutine); endRoutine = null; }
            winSeq = false;
        }

        void OpenLog()
        {
            string json = FullLogJson();
            logText.text = json.Length > 12000 ? json.Substring(0, 12000) + "\n... (truncated here; Copy has everything)" : json;
            logText.rectTransform.sizeDelta = new Vector2(logText.rectTransform.sizeDelta.x, Mathf.Max(400f, logText.preferredHeight + 20f));
            ShowPopup(logPop, true);
        }

        void CopyLog()
        {
            string json = FullLogJson();
            WebBridge.Copy(json);
            Debug.Log("CoinChain log\n" + json);
            Toast("Log copied (also in the browser console)", 1.6f);
        }

        string FullLogJson() { return Log.ToJson(State != null ? State.Banked : 0, State != null ? State.MovesPlayed : 0, movesLeft, runOver); }

        /// <summary>Haptics (G.5): light 10 ms, medium 20, heavy 35, success 20-40-20; off with the Vibration setting.</summary>
        public void Haptic(string kind)
        {
            if (!Settings.Vibration) return;
            haptics++;
            int[] pat = kind == "success" ? new[] { 20, 40, 20 } : kind == "heavy" ? new[] { 35 } : kind == "medium" ? new[] { 20 } : new[] { 10 };
            WebBridge.Vibrate(pat);
        }

        static string ModeName(Mode m) { return m == Mode.Endless ? "Free Play" : m == Mode.Daily ? "Daily Deal" : "40 moves"; }

        // ================================================================== Free Play (Endless) and the Lab's 40-move run

        static ulong SeedFrom(string s)
        {
            s = (s ?? "").Trim();
            ulong v;
            if (ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v)) return v;
            ulong h = 1469598103934665603UL;
            foreach (char c in s) { h ^= c; h *= 1099511628211UL; }
            return h % 1000000UL;
        }

        static ulong DailySeed() { return ulong.Parse(DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)); }
        static string DailyDay() { return DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture); }

        void StartRun(Mode m)
        {
            string typed = m == Mode.Run40 && seedField != null ? seedField.text : "";
            seedFixed = !string.IsNullOrWhiteSpace(typed) || !string.IsNullOrEmpty(WebBridge.Param("seed"));
            ulong s = !string.IsNullOrWhiteSpace(typed) ? SeedFrom(typed) : !string.IsNullOrEmpty(WebBridge.Param("seed")) ? SeedFrom(WebBridge.Param("seed")) : Rng.Mix((ulong)DateTime.UtcNow.Ticks) % 1000000UL;
            StartRun(m, s);
        }

        void Restart()
        {
            if (mode == Mode.Level) { RestartLevel(); return; }
            if (seedFixed || debugRun) StartRun(mode, seed);
            else StartRun(mode, Rng.Mix((ulong)DateTime.UtcNow.Ticks ^ seed) % 1000000UL);
        }

        void StartRun(Mode m, ulong s)
        {
            mode = m;
            seed = s;
            dailyRun = false;
            runSuspended = false;
            bool fixedRules = debugKind == "streak" || debugKind == "dead" || debugKind == "frame";
            runRules = fixedRules ? new RuleSettings() : Settings.Clone();
            if (debugKind == "dead") { runRules.ChainCap = 2; runRules.Variant = (int)Variant.Classic; }
            Cfg = runRules.ToConfig();
            debugRun = false;
            bestOverride = -1;
            var topo = new Topology(Cfg.Width, Cfg.Height, Cfg.Diagonal);
            En = new MoveEnumerator(Cfg, topo);
            State = DebugState() ?? Rules.NewGame(Cfg, seed, En);
            int startMoves = m == Mode.Endless ? EndlessStartMoves : RunMoves;
            int mv;
            if (int.TryParse(WebBridge.Param("moves") ?? "", out mv) && mv > 0) startMoves = mv;
            relaxedRun = m == Mode.Endless && (runRules.Relaxed || WebBridge.Param("relaxed") == "1");
            if (relaxedRun) startMoves = RelaxedMoves;
            movesLeft = displayMoves = startMoves;
            bars = maxStreak = 0;
            changeCents = 0; changeShown = 0f;
            runOver = pendingBar = newBestLast = false;
            runOverBest = -1;
            displayBank = 0;
            undoState = null;
            undoAvailable = true;
            level = null;
            Log.Clear();
            Log.Mode = m == Mode.Endless ? "endless" : "run40";
            Log.Seed = seed;
            Log.Rules = runRules.RulesKey(m == Mode.Endless) + " | " + Cfg + (debugRun ? " | debug " + debugKind : "");
            Log.StartedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            ClearFx();
            HideAllPopups();
            EndTutorial();
            bool wasHome = !inGame;
            inGame = true;
            if (wasHome) FadeTo(gameGroup);
            else { gameRoot.gameObject.SetActive(true); gameGroup.alpha = 1f; }
            fxLayer.gameObject.SetActive(true);
            PlaceBoard();
            board.Rebuild(true);
            lastSettleTime = Time.realtimeSinceStartup;
            ConfigureHud();
            RefreshHud(false);
            screenName = "game";
            TrimBackgrounds();
            Publish();
        }

        void ClearFx()
        {
            foreach (Transform c in fxLayer) if (c.name == "FlyingBill" || c.name == "Float" || c.name == "LandedBill" || c.name == "ChangeDime") Destroy(c.gameObject);
        }

        /// <summary>URL debug boards (?debug=streak|dead|frame) so rare paths can be exercised and screenshotted.</summary>
        GameState DebugState()
        {
            if (debugKind == "streak")
            {
                debugRun = true;
                return Rules.FromRows(Cfg, new[]
                {
                    new[] { 25, 25, 10, 10, 5, 5 },
                    new[] { 25, 25, 10, 10, 5, 5 },
                    new[] { 1, 1, 1, 1, 1, 25 },
                    new[] { 5, 5, 10, 25, 25, 25 },
                    new[] { 10, 10, 5, 25, 25, 1 },
                    new[] { 25, 25, 10, 10, 5, 5 },
                    new[] { 5, 5, 1, 1, 1, 1 },
                }, seed);
            }
            if (debugKind == "dead")
            {
                debugRun = true;
                var rows = new int[7][];
                for (int r = 0; r < 7; r++) rows[r] = new[] { 1, 1, 1, 1, 1, 1 };
                rows[6][0] = 5; rows[6][1] = 5; rows[0][5] = 5; rows[3][3] = 5;
                var s = Rules.FromRows(Cfg, rows, seed);
                s.RefillOverride = new ConstRefill(1);
                return s;
            }
            if (debugKind == "frame")
            {
                debugRun = true;
                var s = Rules.FromRows(Cfg, new[]
                {
                    new[] { 1, 10, 5, 1, 25, 10 }, new[] { 10, 1, 1, 10, 5, 1 }, new[] { 1, 25, 10, 5, 1, 10 }, new[] { 10, 1, 5, 5, 10, 25 },
                    new[] { 25, 5, 5, 1, 1, 5 }, new[] { 1, 10, 1, 25, 10, 1 }, new[] { 5, 1, 10, 1, 5, 10 },
                }, seed);
                s.HotCell = 5 * 6 + 4;
                s.Streak = 2;
                s.Banked = 400;
                return s;
            }
            return null;
        }

        sealed class ConstRefill : IRefillSource
        {
            readonly int v;
            public ConstRefill(int value) { v = value; }
            public int NextCoin(GameState s, int cell) { return v; }
        }

        void StartDebugFrame()
        {
            ShowHome(false);
            StartRun(Mode.Endless, 7);
            movesLeft = displayMoves = 18;
            bars = 3;
            displayBank = 400;
            bestOverride = 900;
            RefreshHud(false);
            var chain = new[] { 4 * 6 + 1, 4 * 6 + 2, 3 * 6 + 2, 3 * 6 + 3, 2 * 6 + 3 };
            StartCoroutine(Demo(chain, 3600f));
        }

        string BestKey(Mode m, RuleSettings r)
        {
            return "best_" + (m == Mode.Endless ? "endless_" : "run40_") + r.RulesKey(m == Mode.Endless) + (debugRun ? "_debug_" + debugKind : "");
        }

        long Best(Mode m, RuleSettings r) { return long.Parse(PlayerPrefs.GetString(BestKey(m, r), "0"), CultureInfo.InvariantCulture); }

        public void OnChainChanged(int[] path, int sum, bool valid)
        {
            if (path != null && path.Length > 0) { HideGoalCard(false); idleSince = Time.realtimeSinceStartup; }
        }

        // ================================================================== moves

        public void CommitChain(int[] path, long dragMs)
        {
            if (mode == Mode.Level) { CommitLevelChain(path, dragMs); return; }
            var move = Rules.PathToMove(State, path);
            var values = new int[path.Length];
            for (int i = 0; i < path.Length; i++) values[i] = State.Cells[path[i]];
            undoState = State.Clone();
            undoMovesLeft = movesLeft;
            undoBars = bars;
            undoMaxStreak = maxStreak;
            undoChange = changeCents;
            var res = Rules.Apply(State, move, En, trace);
            if (!relaxedRun) movesLeft--;
            int refund = 0;
            undoWasBar = res.Sum == GameConfig.Dollar;
            if (undoWasBar)
            {
                bars++;
                pendingBar = true;
                if (mode == Mode.Endless && !relaxedRun) refund = runRules.FuelPerBar * (res.Banked / GameConfig.Dollar);
            }
            movesLeft += refund;
            displayMoves = movesLeft - refund;
            if (res.Streak > maxStreak) maxStreak = res.Streak;
            long now = (long)(Time.realtimeSinceStartup * 1000f);
            Log.Entries.Add(new RunLog.Entry
            {
                Index = State.MovesPlayed, Path = path, Values = values, Sum = res.Sum, Banked = res.Banked, Streak = res.Streak,
                UsedHot = res.UsedHotCoin, Created = res.Created, Ms = now - (long)(lastSettleTime * 1000f), DragMs = dragMs,
                MovesLeftAfter = movesLeft, DeadBoard = res.DeadBoard,
            });
            int streak = res.Streak;
            Haptic("medium");
            board.PlayCommit(path, trace, JarTarget(), banked => OnBarArrive(banked, streak, refund), OnSettled);
            RefreshHud(false);
            Publish();
        }

        void OnBarArrive(int banked, int streak, int refund)
        {
            pendingBar = false;
            Sfx.Clink(25);
            Haptic("medium");
            displayMoves = movesLeft;
            if (!debugRun) PlayerPrefs.SetInt("lifetime_bars", PlayerPrefs.GetInt("lifetime_bars", 0) + 1);
            int mult = Cfg.StreakMultiplier(streak);
            lastMult = mult;
            changeCents = ChangeStep(changeCents, GameConfig.Dollar);
            RefreshHud(false);
            AnimateChange(true);
            JarBump();
            var jp = JarCentre();
            if (mult >= 2) { FloatText("×" + mult, 34, Pal.Gold, jp + new Vector2(-30f, -60f), 1.1f); Toast("Streak ×" + mult, 1.4f); }
            if (refund > 0) FloatText("+" + refund, 26, Pal.Sky, MovesCentre() + new Vector2(0, 60f), 1.1f);
            if (streak >= 3) Confetti(jp + new Vector2(-40f, -40f), 22);
            CheckRunOver();
        }

        /// <summary>A short number that floats up and fades (numeral style, ink or token colour, white outline).</summary>
        void FloatText(string text, float size, Color c, Vector2 pos, float seconds, float rise = 24f)
        {
            var rt = Ui.Rect("Float", fxLayer);
            var st = Theme.Type("numeral_m", ctx.Compact);
            st.Size = size; st.Color = c; st.StrokeW = 2f; st.StrokeColor = Color.white;
            var t = TextKit.Make(rt, st);
            t.text = text;
            t.alignment = TextAlignmentOptions.Center;
            Ui.PlaceCentre(rt, pos.x, pos.y, 240, size * 1.6f);
            Vector2 p0 = rt.anchoredPosition;
            Tween.Run(seconds, k =>
            {
                if (t == null) return;
                rt.anchoredPosition = p0 + new Vector2(0, rise * Ui.EaseOutCubic(k));
                rt.localScale = Vector3.one * (Motion.Reduce ? 1f : k < 0.15f ? Mathf.Lerp(0.6f, 1.15f, k / 0.15f) : Mathf.Lerp(1.15f, 1f, (k - 0.15f) / 0.85f));
                t.alpha = k < 0.7f ? 1f : 1f - (k - 0.7f) / 0.3f;
            }, () => { if (t != null) Destroy(rt.gameObject); });
        }

        /// <summary>Paper scraps (the kit's confetti sprites; F.25: no fireworks). Off with Reduce motion.</summary>
        void Confetti(Vector2 framePos, int count, RectTransform parent = null, bool behind = false)
        {
            if (Motion.Reduce) return;
            confettiBursts++;
            if (parent == null) { parent = topLayer; topLayer.SetAsLastSibling(); }
            for (int i = 0; i < count; i++)
            {
                string id = "confetti_" + (3 + (i * 7) % 20).ToString("00");
                var info = Theme.I(id);
                float w = 14f + UnityEngine.Random.value * 8f, h = info != null ? w / info.Aspect : w * 0.6f;
                var img = Ui.Sprite("Bit", parent, id, framePos.x, framePos.y, w, h);
                if (behind) img.transform.SetAsFirstSibling();
                var rt = img.rectTransform;
                float ang = UnityEngine.Random.Range(-160f, -20f) * Mathf.Deg2Rad;
                float sp = UnityEngine.Random.Range(140f, 300f);
                Vector2 v = new Vector2(Mathf.Cos(ang) * sp, Mathf.Sin(ang) * sp);
                float spin = UnityEngine.Random.Range(-540f, 540f);
                Vector2 p0 = framePos;
                float life = UnityEngine.Random.Range(0.8f, 1.15f);
                Tween.Run(life, k =>
                {
                    if (img == null) return;
                    float tt = k * life;
                    Vector2 p = p0 + v * tt + new Vector2(0, 520f * tt * tt);
                    rt.anchoredPosition = new Vector2(p.x, -p.y);
                    rt.localRotation = Quaternion.Euler(0, 0, spin * tt);
                    img.color = new Color(1, 1, 1, k < 0.75f ? 1f : 1f - (k - 0.75f) / 0.25f);
                }, () => { if (img != null) Destroy(img.gameObject); });
            }
        }

        void OnSettled()
        {
            lastSettleTime = Time.realtimeSinceStartup;
            idleSince = Time.realtimeSinceStartup;
            RefreshHud(true);
            OnBoardSettledTutorial();
            Publish();
            CheckRunOver();
        }

        void CheckRunOver()
        {
            if (mode == Mode.Level) { CheckLevelEnd(); return; }
            if (runOver || board.Busy || pendingBar || movesLeft > 0 || relaxedRun) return;
            runOver = true;
            long bank = State.Banked;
            long best = Best(mode, runRules);
            bool newBest = bank > best && bank > 0;
            newBestLast = newBest;
            if (newBest) PlayerPrefs.SetString(BestKey(mode, runRules), bank.ToString(CultureInfo.InvariantCulture));
            PlayerPrefs.Save();
            runOverBest = Math.Max(best, bank);
            // E.9: Free Play pays no savings; the card is "Run over · $8.20 · Best $12.40" with Play Again / Home
            overPop.L.Text("tab_title", mode == Mode.Endless ? "Run over" : "Run complete");
            overPop.L.Text("amount", Ui.Tab(Ui.Money(bank)));
            overPop.L.Text("best", newBest ? "New best" : "Best " + Ui.Money(runOverBest));
            overPop.L.Text("stats", State.MovesPlayed + " moves · " + bars + (bars == 1 ? " bill" : " bills") + " · best streak " + maxStreak);
            StartCoroutine(ShowOverLater(newBest));
            Publish();
        }

        IEnumerator ShowOverLater(bool newBest)
        {
            yield return new WaitForSeconds(0.45f);
            if (!runOver) yield break;
            ShowPopup(overPop, true);
            RefreshHud(false);
            if (newBest)
            {
                yield return new WaitForSeconds(0.15f);
                Confetti(new Vector2(ctx.W / 2f, ctx.H / 2f - 160f), 30, overPop.Root, false);
            }
        }

        void Undo()
        {
            if (mode == Mode.Level) { UndoLevel(); return; }
            if (!undoAvailable || undoState == null || board.Busy || pendingBar || runOver || !inGame) return;
            State = undoState;
            undoState = null;
            undoAvailable = false;
            if (undoWasBar && !debugRun) PlayerPrefs.SetInt("lifetime_bars", Mathf.Max(0, PlayerPrefs.GetInt("lifetime_bars", 0) - 1));
            movesLeft = displayMoves = undoMovesLeft;
            bars = undoBars;
            maxStreak = undoMaxStreak;
            changeCents = undoChange;
            changeShown = Mathf.Min(changeCents, GameConfig.Dollar);
            displayBank = State.Banked;
            for (int i = Log.Entries.Count - 1; i >= 0; i--) if (!Log.Entries[i].Undone) { Log.Entries[i].Undone = true; break; }
            Log.Undos++;
            board.Rebuild(false);
            lastSettleTime = Time.realtimeSinceStartup;
            RefreshHud(false);
            Toast("Undone. One undo per try.", 2f);
            Publish();
        }

        // ================================================================== demo + automation hooks

        IEnumerator Demo(int[] fixedPath, float hold)
        {
            yield return new WaitForSeconds(1.0f);
            while (board.Busy) yield return null;
            var path = fixedPath ?? board.FindDemoPath();
            if (path == null) { demoState = "nopath"; Publish(); yield break; }
            demoState = "selecting";
            board.DemoBegin();
            foreach (int c in path) { board.AddCell(c); yield return new WaitForSeconds(0.16f); }
            demoState = "holding";
            Publish();
            float h;
            if (float.TryParse(WebBridge.Param("demohold") ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out h)) hold = h;
            yield return new WaitForSeconds(hold);
            int before = State.MovesPlayed;
            demoState = "committing";
            board.DemoRelease();
            while (board.Busy || pendingBar) yield return null;
            demoState = State.MovesPlayed == before + 1 ? "done" : "failed";
            Publish();
        }

        string OverlayName()
        {
            if (confirmPop != null && confirmPop.Open) return "confirm";
            if (winSeq) return "winseq";
            string c = CampaignOverlayName();
            if (c.Length > 0) return c;
            Popup top = null;
            foreach (var p in popups) if (p.Open && (top == null || p.Root.GetSiblingIndex() > top.Root.GetSiblingIndex())) top = p;
            return top != null ? top.Name.ToLowerInvariant() : "";
        }

        void Publish()
        {
            var sb = new StringBuilder(1600);
            sb.Append("{\"screen\":\"").Append(inGame ? "game" : screenName).Append('"');
            sb.Append(",\"overlay\":\"").Append(OverlayName()).Append('"');
            sb.Append(",\"demo\":\"").Append(demoState).Append('"');
            sb.Append(",\"version\":\"").Append(Version).Append('"');
            sb.Append(",\"profile\":\"").Append(ctx.Profile).Append('"');
            if (SceneMode) sb.Append(",\"scene\":\"").Append(sceneName).Append("\",\"sceneReady\":").Append(sceneReady ? "true" : "false");
            sb.Append(",\"frameSize\":[").Append(ctx.W.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(ctx.H.ToString("0.##", CultureInfo.InvariantCulture)).Append(']');
            sb.Append(",\"safe\":[").Append(ctx.Safe.y.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append((ctx.H - ctx.Safe.yMax).ToString("0.##", CultureInfo.InvariantCulture)).Append(']');
            sb.Append(",\"lifetimeBars\":").Append(PlayerPrefs.GetInt("lifetime_bars", 0));
            sb.Append(",\"bestEndless\":").Append(Best(Mode.Endless, Settings));
            sb.Append(",\"reduceMotion\":").Append(Motion.Reduce ? "true" : "false");
            sb.Append(",\"sound\":").Append(Settings.Sound ? "true" : "false");
            sb.Append(",\"music\":").Append(Settings.Music ? "true" : "false");
            sb.Append(",\"vibration\":").Append(Settings.Vibration ? "true" : "false");
            sb.Append(",\"haptics\":").Append(haptics);
            if (labRows != null) sb.Append(",\"labScrollY\":").Append(labRows.anchoredPosition.y.ToString("0.#", CultureInfo.InvariantCulture));
            if (State != null && inGame)
            {
                sb.Append(",\"mode\":\"").Append(dailyRun ? "daily" : Log.Mode).Append('"');
                sb.Append(",\"debug\":\"").Append(debugKind).Append('"');
                sb.Append(",\"seed\":").Append(seed);
                sb.Append(",\"movesLeft\":").Append(movesLeft);
                sb.Append(",\"movesShown\":").Append(displayMoves);
                sb.Append(",\"movesPlayed\":").Append(State.MovesPlayed);
                sb.Append(",\"bank\":").Append(State.Banked);
                sb.Append(",\"bars\":").Append(bars);
                sb.Append(",\"streak\":").Append(State.Streak);
                sb.Append(",\"hot\":").Append(State.HotCell);
                sb.Append(",\"busy\":").Append(board.Busy || pendingBar ? "true" : "false");
                sb.Append(",\"runOver\":").Append(runOver ? "true" : "false");
                sb.Append(",\"newBest\":").Append(newBestLast ? "true" : "false");
                sb.Append(",\"runOverBest\":").Append(runOverBest);
                sb.Append(",\"bestThisMode\":").Append(mode == Mode.Level ? 0 : Best(mode, runRules));
                sb.Append(",\"capHits\":").Append(Log.CapHits);
                sb.Append(",\"cancels\":").Append(Log.Cancels);
                sb.Append(",\"deadBoards\":").Append(DeadBoards);
                sb.Append(",\"lastMult\":").Append(lastMult);
                sb.Append(",\"confetti\":").Append(confettiBursts);
                sb.Append(",\"undoAvailable\":").Append(undoAvailable ? "true" : "false");
                sb.Append(",\"chainCap\":").Append(Cfg.EffectiveMaxChain);
                sb.Append(",\"bar4Q\":").Append(Cfg.Bar == BarRule.FourQuarters ? "true" : "false");
                sb.Append(",\"cols\":").Append(Cfg.Width).Append(",\"rows\":").Append(Cfg.Height);
                var r = board.GridScreenRect();
                sb.Append(",\"grid\":{\"x\":").Append(r.x.ToString("0.#####", CultureInfo.InvariantCulture))
                  .Append(",\"y\":").Append(r.y.ToString("0.#####", CultureInfo.InvariantCulture))
                  .Append(",\"w\":").Append(r.width.ToString("0.#####", CultureInfo.InvariantCulture))
                  .Append(",\"h\":").Append(r.height.ToString("0.#####", CultureInfo.InvariantCulture)).Append('}');
                sb.Append(",\"change\":").Append(changeCents).Append(",\"changeShown\":").Append(Mathf.RoundToInt(changeShown));
                sb.Append(",\"mergeFloats\":").Append(mergeFloats).Append(",\"lastGain\":").Append(lastGain);
                sb.Append(",\"relaxed\":").Append(relaxedRun ? "true" : "false");
                AppendHudState(sb);
                board.AppendState(sb);
                sb.Append(",\"cells\":[");
                for (int i = 0; i < State.Cells.Length; i++) { if (i > 0) sb.Append(','); sb.Append(State.Cells[i]); }
                sb.Append(']');
            }
            var corners = new Vector3[4];
            frame.GetWorldCorners(corners);
            sb.Append(",\"frameRect\":{\"x\":").Append((corners[1].x / Screen.width).ToString("0.#####", CultureInfo.InvariantCulture))
              .Append(",\"y\":").Append((1f - corners[1].y / Screen.height).ToString("0.#####", CultureInfo.InvariantCulture))
              .Append(",\"w\":").Append(((corners[2].x - corners[1].x) / Screen.width).ToString("0.#####", CultureInfo.InvariantCulture))
              .Append(",\"h\":").Append(((corners[1].y - corners[0].y) / Screen.height).ToString("0.#####", CultureInfo.InvariantCulture)).Append('}');
            AppendToastState(sb);
            AppendButtons(sb);
            AppendCampaignState(sb);
            AppendTutorialState(sb);
            if (auditJson != null) sb.Append(",\"audit\":").Append(auditJson);
            if (rectsJson != null) sb.Append(",\"rects\":").Append(rectsJson);
            sb.Append(",\"screenPx\":[").Append(Screen.width).Append(',').Append(Screen.height).Append("]}");
            WebBridge.Publish(sb.ToString());
        }

        // ================================================================== scene facts for the browser checks

        /// <summary>Every visible, clickable button: name + rect in frame pt (taps use these instead of fixed coordinates).</summary>
        void AppendButtons(StringBuilder sb)
        {
            sb.Append(",\"buttons\":[");
            bool first = true;
            foreach (var b in frame.GetComponentsInChildren<UiButton>(false))
            {
                Rect r;
                if (!HitRect(b, out r)) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"n\":\"").Append(b.gameObject.name.Replace("\"", "'")).Append("\",\"x\":").Append(r.x.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append(",\"y\":").Append(r.y.ToString("0.#", CultureInfo.InvariantCulture)).Append(",\"w\":").Append(r.width.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append(",\"h\":").Append(r.height.ToString("0.#", CultureInfo.InvariantCulture)).Append(",\"on\":").Append(b.Interactable ? "true" : "false").Append('}');
            }
            foreach (var t in frame.GetComponentsInChildren<UiToggle>(false))
            {
                Rect r;
                if (!ToggleRect(t, out r)) continue;
                sb.Append(first ? "" : ",");
                first = false;
                sb.Append("{\"n\":\"").Append(t.gameObject.name).Append("\",\"x\":").Append(r.x.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append(",\"y\":").Append(r.y.ToString("0.#", CultureInfo.InvariantCulture)).Append(",\"w\":").Append(r.width.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append(",\"h\":").Append(r.height.ToString("0.#", CultureInfo.InvariantCulture)).Append(",\"on\":true,\"toggle\":").Append(t.Get != null && t.Get() ? "true" : "false").Append('}');
            }
            sb.Append(']');
        }

        bool ToggleRect(UiToggle t, out Rect r)
        {
            r = default;
            foreach (var g in t.GetComponentsInParent<CanvasGroup>()) if (g.alpha < 0.05f || !g.blocksRaycasts) return false;
            var hit = t.transform.Find("Hit") as RectTransform;
            r = FrameRect(hit != null ? hit : (RectTransform)t.transform);
            return true;
        }

        /// <summary>Union of a button's raycast graphics in frame pt (its real touch area), only when visible and on top.</summary>
        bool HitRect(UiButton b, out Rect r)
        {
            r = default;
            foreach (var g in b.GetComponentsInParent<CanvasGroup>()) if (g.alpha < 0.05f || !g.blocksRaycasts) return false;
            bool any = false;
            foreach (var gr in b.GetComponentsInChildren<Graphic>(false))
            {
                if (!gr.raycastTarget || !gr.enabled) continue;
                if (gr.GetComponentInParent<UiButton>() != b) continue;
                var fr = FrameRect(gr.rectTransform);
                r = any ? Rect.MinMaxRect(Mathf.Min(r.xMin, fr.xMin), Mathf.Min(r.yMin, fr.yMin), Mathf.Max(r.xMax, fr.xMax), Mathf.Max(r.yMax, fr.yMax)) : fr;
                any = true;
            }
            return any;
        }

        /// <summary>A rect in frame pt, y down (from world corners, so rotation and scale are included).</summary>
        public Rect FrameRect(RectTransform rt)
        {
            var c = new Vector3[4];
            rt.GetWorldCorners(c);
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (var w in c)
            {
                Vector3 l = frame.InverseTransformPoint(w);
                float fx = l.x + ctx.W / 2f, fy = ctx.H / 2f - l.y;
                x0 = Mathf.Min(x0, fx); x1 = Mathf.Max(x1, fx);
                y0 = Mathf.Min(y0, fy); y1 = Mathf.Max(y1, fy);
            }
            return Rect.MinMaxRect(x0, y0, x1, y1);
        }

        string auditJson, rectsJson;

        /// <summary>unityInstance.SendMessage("CoinChain", "RequestAudit"): measures every visible text (rendered size in pt)
        /// and every visible button's touch area, and publishes the smallest of each with the offenders (text >= 13 pt,
        /// touch targets >= 44 pt).</summary>
        public void RequestAudit(string unused)
        {
            float frameScale = frame.lossyScale.y;
            var small = new List<string>();
            float minText = 999f;
            string minTextName = "";
            int texts = 0;
            foreach (var t in frame.GetComponentsInChildren<TextMeshProUGUI>(false))
            {
                if (!t.enabled || string.IsNullOrWhiteSpace(t.text) || t.color.a < 0.05f) continue;
                if (t.name == "IconArt") continue;   // lettering that is part of an icon's art (the IOU slip), not reading text
                bool hidden = false;
                foreach (var g in t.GetComponentsInParent<CanvasGroup>()) if (g.alpha < 0.05f) { hidden = true; break; }
                if (hidden) continue;
                var fr = FrameRect(t.rectTransform);
                if (fr.xMax < -10 || fr.xMin > ctx.W + 10 || fr.yMax < 0 || fr.yMin > ctx.H) continue;
                if (!InsideMasks(t)) continue;
                texts++;
                float pt = t.fontSize * Mathf.Abs(t.rectTransform.lossyScale.y) / Mathf.Max(1e-6f, frameScale);
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(t.text, "<size=(\\d+)%>"))
                    pt = Mathf.Min(pt, t.fontSize * int.Parse(m.Groups[1].Value) / 100f * Mathf.Abs(t.rectTransform.lossyScale.y) / Mathf.Max(1e-6f, frameScale));
                if (pt < minText) { minText = pt; minTextName = Path(t.transform) + " '" + Clip(t.text) + "'"; }
                if (pt < 12.95f && small.Count < 12) small.Add(Path(t.transform) + " " + pt.ToString("0.#", CultureInfo.InvariantCulture) + "pt '" + Clip(t.text) + "'");
            }
            var smallT = new List<string>();
            float minTarget = 999f;
            string minTargetName = "";
            int targets = 0;
            foreach (var b in frame.GetComponentsInChildren<UiButton>(false))
            {
                Rect r;
                if (!HitRect(b, out r)) continue;
                if (r.yMax < 0 || r.yMin > ctx.H) continue;
                if (!InsideMasks(b.GetComponentInChildren<Graphic>())) continue;
                targets++;
                float m = Mathf.Min(r.width, r.height);
                if (m < minTarget) { minTarget = m; minTargetName = Path(b.transform); }
                if (m < 43.9f && smallT.Count < 12) smallT.Add(Path(b.transform) + " " + r.width.ToString("0") + "x" + r.height.ToString("0"));
            }
            foreach (var t in frame.GetComponentsInChildren<UiToggle>(false))
            {
                Rect r;
                if (!ToggleRect(t, out r)) continue;
                targets++;
                float m = Mathf.Min(r.width, r.height);
                if (m < minTarget) { minTarget = m; minTargetName = Path(t.transform); }
                if (m < 43.9f) smallT.Add(Path(t.transform) + " " + r.width.ToString("0") + "x" + r.height.ToString("0"));
            }
            var sb = new StringBuilder();
            sb.Append("{\"overlay\":\"").Append(OverlayName()).Append("\",\"screen\":\"").Append(inGame ? "game" : screenName).Append('"');
            sb.Append(",\"texts\":").Append(texts).Append(",\"minText\":").Append(minText.ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append(",\"minTextName\":\"").Append(Esc(minTextName)).Append('"');
            sb.Append(",\"smallTexts\":[").Append(string.Join(",", small.ConvertAll(x => "\"" + Esc(x) + "\""))).Append(']');
            sb.Append(",\"targets\":").Append(targets).Append(",\"minTarget\":").Append(minTarget.ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append(",\"minTargetName\":\"").Append(Esc(minTargetName)).Append('"');
            sb.Append(",\"smallTargets\":[").Append(string.Join(",", smallT.ConvertAll(x => "\"" + Esc(x) + "\""))).Append(']');
            sb.Append(",\"stamp\":").Append(Time.frameCount).Append('}');
            auditJson = sb.ToString();
            Publish();
        }

        /// <summary>unityInstance.SendMessage("CoinChain", "RequestRects", "id1,id2,..."): frame-pt rects (unrotated layout
        /// rects of every built layout node with that id that is visible, plus board cells as board:r:c), for the design
        /// comparison. Publishes window.__coinchain.rects.</summary>
        public void RequestRects(string ids)
        {
            var want = new HashSet<string>((ids ?? "").Split(','));
            var sb = new StringBuilder("{");
            bool first = true;
            foreach (var l in layouts)
            {
                if (!l.Root.gameObject.activeInHierarchy) continue;
                foreach (var kv in l.Nodes)
                {
                    var n = kv.Value;
                    if (!want.Contains(kv.Key) || n.Rt == null || !n.Rt.gameObject.activeInHierarchy) continue;
                    bool hidden = false;
                    foreach (var g in n.Rt.GetComponentsInParent<CanvasGroup>()) if (g.alpha < 0.05f) { hidden = true; break; }
                    if (hidden) continue;
                    var r = UnrotatedFrameRect(n);
                    sb.Append(first ? "" : ",").Append('"').Append(l.Name).Append('/').Append(kv.Key).Append("\":[")
                      .Append(r.x.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(r.y.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
                      .Append(r.width.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(r.height.ToString("0.##", CultureInfo.InvariantCulture)).Append(']');
                    first = false;
                }
            }
            if (mapRoot != null && mapRoot.gameObject.activeInHierarchy)
                foreach (var kv in mapNodeRects)
                {
                    var r = kv.Value;
                    float y = r.y - mapContent.anchoredPosition.y;
                    sb.Append(first ? "" : ",").Append("\"map/n").Append(kv.Key).Append("\":[").Append(r.x.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(y.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
                      .Append(r.width.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(r.height.ToString("0.##", CultureInfo.InvariantCulture)).Append(']');
                    first = false;
                }
            if (inGame && State != null)
            {
                var br = board.BoardRect;
                sb.Append(first ? "" : ",").Append("\"board\":[").Append(br.x.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(br.y.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
                  .Append(br.width.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(br.height.ToString("0.##", CultureInfo.InvariantCulture)).Append(']');
            }
            sb.Append('}');
            rectsJson = sb.ToString();
            Publish();
        }

        /// <summary>A node's rect in frame pt as laid out (scale animations and rotation removed), from its world position.</summary>
        Rect UnrotatedFrameRect(LNode n)
        {
            if (n.Type == "text" || n.InRotated) return n.R;   // laid out from R; rotation removed like the design's rects
            var rt = n.Rt;
            Vector3 c = rt.TransformPoint(Vector3.zero);
            Vector3 l = frame.InverseTransformPoint(c);
            float cx = l.x + ctx.W / 2f, cy = ctx.H / 2f - l.y;
            return new Rect(cx - n.R.width / 2f, cy - n.R.height / 2f, n.R.width, n.R.height);
        }

        bool InsideMasks(Graphic g)
        {
            if (g == null) return true;
            foreach (var m in g.GetComponentsInParent<RectMask2D>())
            {
                if (m.transform == frame) continue;
                var a = FrameRect(m.rectTransform);
                var b = FrameRect(g.rectTransform);
                if (!a.Overlaps(b)) return false;
            }
            return true;
        }

        static string Clip(string s) { s = System.Text.RegularExpressions.Regex.Replace(s, "<[^>]+>", ""); return s.Length > 24 ? s.Substring(0, 24) : s; }
        static string Esc(string s) { return s.Replace("\\", "/").Replace("\"", "'").Replace("\n", " "); }
        string Path(Transform t)
        {
            var parts = new List<string>();
            for (var x = t; x != null && x != frame; x = x.parent) parts.Add(x.name);
            parts.Reverse();
            if (parts.Count > 4) parts.RemoveRange(0, parts.Count - 4);
            return string.Join("/", parts);
        }
    }
}
