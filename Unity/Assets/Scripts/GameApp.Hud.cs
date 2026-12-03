using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CoinChain.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoinChain.Game
{
    /// <summary>
    /// Gameplay screen = layout "gameplay" (_play_base.json): background, HUD row (goal note with remaining counts and the
    /// PAID stamp, moves pill (coral at 3 or fewer), pause), the board slot centred between the HUD and the bottom bar,
    /// bottom bar (undo with its counter, change meter "65¢ toward $1", the jar with its label, filling through six levels
    /// as savings toward the current wish grow). Levels 1-2 hide undo; levels 1-3 hide the jar and the meter (D.2).
    /// Toasts = layout "toast" (one at a time, in the lane between the HUD and the board, 2.2 s).
    /// </summary>
    public sealed partial class GameApp
    {
        Layout gameL, toastL;
        RectTransform gameRoot, homeRoot;
        CanvasGroup gameGroup, homeGroup;
        int lastMovesShown = -1;
        float toastUntil;
        readonly Queue<KeyValuePair<string, float>> toastQueue = new Queue<KeyValuePair<string, float>>();
        public string LastToast = "";
        public int Toasts;
        readonly List<GoalSlot> goalSlots = new List<GoalSlot>();
        bool movesLow;
        string goalLabelText = "";

        sealed class GoalSlot { public string Group, Icon, Count; public Image Stamp, Chip; public TextMeshProUGUI ChipText; public int Shown = int.MinValue; public bool Done; public string Text = ""; }

        void BuildGame()
        {
            gameL = NewLayout("gameplay", viewLayer, true);
            gameRoot = gameL.Root;
            gameRoot.name = "Game";
            gameGroup = Ui.Group(gameRoot.gameObject);
            Wire(gameL, "pause", "Pause", OpenPause);
            Wire(gameL, "undo", "Undo", Undo);
            gameL["goal_note"].Rt.name = "GoalNote";
            // round 5 (owner): a narrow portrait Goals note at the left (gen14 paper as a 9-slice, curl kept), the Moves badge
            // centred on the screen, Pause at the right margin; see LayoutHudNote
            gameL.Patch("goal_note", "rotate", -1.0);
            if (Theme.Has("note_tall")) { gameL.Patch("goal_note", "sprite", "note_tall"); gameL.SetSprite("goal_note", "note_tall"); }
            gameL.Relayout();
            gameL["moves"].Rt.name = "MovesPill";
            gameL["jar"].Rt.name = "Jar";
            gameL["meter"].Rt.name = "ChangeMeter";
            var bn = gameL["board"];
            board = bn.Rt.gameObject.AddComponent<BoardView>();
            bn.Rt.name = "Board";
            goalSlots.Add(new GoalSlot { Group = "g1", Icon = "g1_icon", Count = "g1_count" });
            goalSlots.Add(new GoalSlot { Group = "g2", Icon = "g2_icon", Count = "g2_count" });
        }

        void BuildToast()
        {
            toastL = NewLayout("toast", overlayLayer, false);
            toastL.Root.name = "ToastLayer";
            toastL.Show("shiny", false);
            var t = toastL["toast"];
            t.Rt.name = "Toast";
            Ui.Group(t.Rt.gameObject).blocksRaycasts = false;
            t.Rt.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ toasts (F.19)

        /// <summary>Toast: one line of paper, 2.2 s, slides down 12 pt and fades in 180 ms; one at a time, queued.</summary>
        public void Toast(string msg, float seconds = 2.2f)
        {
            LastToast = msg;
            var t = toastL["toast"];
            if (t.Rt.gameObject.activeSelf && Time.unscaledTime < toastUntil - 0.05f)
            {
                if (toastQueue.Count < 3) toastQueue.Enqueue(new KeyValuePair<string, float>(msg, seconds));
                return;
            }
            ShowToastNow(msg, seconds);
        }

        void ShowToastNow(string msg, float seconds)
        {
            LastToast = msg;
            Toasts++;
            var t = toastL["toast"];
            // width: the line + 24 pt each side, at most 342 (328 compact)
            var st = Theme.Type("body_l", ctx.Compact);
            if (ctx.Compact) { st.Size = 15; st.Line = 20; }
            float maxW = ctx.Compact ? 328f : 342f;
            float w = Mathf.Clamp(TextKit.Width(msg, st) + 48f, 160f, maxW);
            toastL.Patch("toast", "w", (double)w);
            // the coach line holds the lane above the board while a coach step shows: the toast goes below the board
            if (!inGame) { toastL.Patch("toast", "center_between", "~"); toastL.Patch("toast", "y", 120.0); }
            else if (coachLineOn) { toastL.Patch("toast", "center_between", new List<object> { "board", "bottombar" }); toastL.Patch("toast", "y", null); }
            else { toastL.Patch("toast", "center_between", null); toastL.Patch("toast", "y", null); }
            toastL.Relayout();
            t.Rt.gameObject.SetActive(true);
            toastL.Text("toast_text", msg);
            overlayLayer.SetAsLastSibling();
            popupLayer.SetAsLastSibling();
            topLayer.SetAsLastSibling();
            if (!inGame || AnyPopup) toastL.Root.SetParent(topLayer, false); else toastL.Root.SetParent(overlayLayer, false);
            toastL.Root.SetAsLastSibling();
            toastUntil = Time.unscaledTime + seconds;
            var g = Ui.Group(t.Rt.gameObject);
            var rt = t.Rt;
            Vector2 rest = rt.anchoredPosition;
            Tween.Run(Motion.D(0.18f), k => { g.alpha = Ui.EaseOutCubic(k); if (!Motion.Reduce) rt.anchoredPosition = rest + new Vector2(0, 12f * (1f - Ui.EaseOutCubic(k))); }, () => { g.alpha = 1f; rt.anchoredPosition = rest; }, rt);
        }

        void UpdateToast()
        {
            var t = toastL["toast"];
            if (!t.Rt.gameObject.activeSelf || Time.unscaledTime < toastUntil) return;
            if (toastQueue.Count > 0) { var n = toastQueue.Dequeue(); ShowToastNow(n.Key, n.Value); return; }
            var g = Ui.Group(t.Rt.gameObject);
            var rt = t.Rt;
            if (Tween.Busy(rt)) return;
            toastUntil = float.MaxValue;
            Tween.Run(Motion.D(0.18f), k => g.alpha = 1f - k, () => { rt.gameObject.SetActive(false); g.alpha = 1f; toastUntil = 0; }, rt);
        }

        // ------------------------------------------------------------------ board placement

        /// <summary>The board: the layout slot (374 / 344 pt wide, centred between the HUD and the bottom bar), sized for the
        /// level's columns and rows. Overlays that refer to "board" (goal card, toast lane, coach bubble) use the live rect.</summary>
        void PlaceBoard()
        {
            if (State == null) return;
            ctx.Fixed.Remove("board");
            gameL.Relayout();
            var slot = gameL["board"].R;
            var hud = gameL.RectOf("hud");
            var bar = gameL.RectOf("bottombar");
            // the jar stands taller than the bar: centre the board between the HUD and the jar's top (equal gaps)
            float barTop = bar.y;
            var jar = gameL["jar"];
            if (jar != null && jar.Active) barTop = Mathf.Min(barTop, jar.R.y);
            // round 5: the board keeps 12 pt clear of the (taller) Goals note
            // (sized for the tallest note, two goal rows, so the board does not move between levels)
            float top = hud.yMax;
            var mv = gameL["moves"];
            if (mv != null) top = Mathf.Max(top, mv.R.y + (ctx.Compact ? 98f : 112f) + 12f);
            var band = Rect.MinMaxRect(slot.x, top, slot.xMax, barTop);
            var r = BoardView.Fit(slot, band, State.Topo.Width, State.Topo.Height);
            ctx.Fixed["board"] = r;
            gameL.Relayout();
            board.Configure(r, mode == Mode.Level ? levelTiles : 0UL);
            foreach (var l in layouts) if (l != gameL) l.Relayout();
        }

        // ------------------------------------------------------------------ per-run setup + refresh

        /// <summary>Which bottom-bar pieces show (progressive reveal in levels 1-4) and what the goal note holds.</summary>
        void ConfigureHud()
        {
            bool lv = mode == Mode.Level;
            int id = lv && !dailyRun ? levelId : 99;
            gameL.Show("undo", id >= 3);
            gameL.Show("jar", id >= 4);
            gameL.Show("meter", id >= 4);
            foreach (var g in goalSlots)
            {
                if (g.Stamp != null) Destroy(g.Stamp.gameObject);
                if (g.Chip != null) Destroy(g.Chip.gameObject);
                g.Stamp = g.Chip = null;
                g.Shown = int.MinValue;
                g.Done = false;
            }
            bool goals = lv && level != null;
            int n = goals ? levelDef.Goals.Length : 0;
            goalLabelText = goals ? (dailyRun ? "Today's deal" : "Goals") : mode == Mode.Endless ? (relaxedRun ? "Free Play · no limit" : "Free Play") : "40 moves";
            gameL.Text("goal_label", goalLabelText);
            // one goal: the row narrows to one slot (as the tutorial layout patches it); Free Play: the amount in one slot
            gameL.Unpatch("goal_row"); gameL.Unpatch("g1"); gameL.Unpatch("g1_count"); gameL.Unpatch("g2");
            gameL.Patch("g2", "hidden", n < 2);
            gameL.Show("g2", n >= 2);
            if (n < 2) gameL.Patch("goal_row", "w", 64.0);
            if (!goals)
            {
                gameL.Patch("goal_row", "w", ctx.Compact ? 124.0 : 144.0);
                gameL.Patch("g1", "w", ctx.Compact ? 124.0 : 144.0);
                gameL.Patch("g1_count", "x", 0.0);
                gameL.Patch("g1_count", "insetx", new List<object> { 0.0, 0.0 });
                gameL.Patch("g1_count", "align", "center");
            }
            gameL.Show("g1_icon", goals);
            for (int i = 0; i < n && i < 2; i++)
            {
                var g = levelDef.Goals[i];
                var slot = goalSlots[i];
                gameL.SetSprite(slot.Icon, GoalIcon(g));
                IouMark(gameL[slot.Icon]);
                if (g.Type == GoalType.StreakBars)
                {
                    var icon = gameL[slot.Icon];
                    slot.Chip = Ui.Image("StreakChip", icon.Rt, Theme.S("streak_chip"));
                    slot.Chip.type = Image.Type.Sliced;
                    Ui.PlaceCentre(slot.Chip.rectTransform, icon.R.width * 0.78f, icon.R.height * 0.82f, 24, 15);
                    var crt = Ui.Rect("Text", slot.Chip.rectTransform);
                    Ui.Stretch(crt);
                    var st = Theme.Type("caption", ctx.Compact);
                    slot.ChipText = TextKit.Make(crt, st);
                    slot.ChipText.text = "×" + g.Value;
                    slot.ChipText.alignment = TextAlignmentOptions.Center;
                }
            }
            LayoutHudNote(goals ? n : 1, goals);
            gameL.Relayout();
            gameL.SetSprite("moves", "moves_pill");
            // the gen12 jar's paper band sits a little lower than the gen11 one the layout was measured with
            gameL.Patch("jar_label", "y", ctx.Compact ? 4.0 : 7.0);
            gameL.Relayout();
            movesLow = false;
            gameL.Rt("moves").localScale = Vector3.one;
            lastMovesShown = -1;
        }

        /// <summary>Round 5 (owner): the HUD top bar. The Moves badge is centred on the screen; the Goals note sits between the
        /// left margin and the badge (at least 12 pt gap), 108 pt wide (100 compact), its top on the badge's top; goals stack
        /// one per row (icon 30 / 28 pt, count in Nunito Black 22 to its right, 8 / 6 pt row gap) under the "Goals" label
        /// (two lines when the label is long: "Today's deal", "Free Play · no limit"). The note's height follows the rows
        /// (a one-goal note is shorter); with two goals it hangs at most 24 pt below the badge.</summary>
        void LayoutHudNote(int rows, bool icons)
        {
            bool cpt = ctx.Compact;
            float noteW = cpt ? 100f : 108f, icon = cpt ? 28f : 30f, rowH = cpt ? 28f : 30f, gap = cpt ? 6f : 8f;
            float labelY = cpt ? 7f : 10f, padB = cpt ? 9f : 12f, inset = 10f;
            var hud = gameL.RectOf("hud");
            float badgeW = cpt ? 96f : 100f, badgeH = cpt ? 80f : 88f;
            // badge: its centre on the screen's centre line
            gameL.Patch("moves", "x", (double)(ctx.W / 2f - hud.x - badgeW / 2f));
            // label: one line, or two when it does not fit the note
            var lst = Theme.Type("caption", cpt);
            string label = goalLabelText;
            float labelW = noteW - 2f * inset;
            // (the measure leaves out tracking and the bold "·": 12% margin)
            bool twoLine = TextKit.Width(label, lst) * 1.12f + label.Length * lst.Tracking > labelW && label.IndexOf(' ') > 0;
            if (twoLine) gameL.Text("goal_label", TwoLines(label, labelW, "caption"));
            float labelH = twoLine ? 2f * lst.Line : lst.Line;
            float rowsY = labelY + labelH + (cpt ? 4f : 6f);
            float noteH = rowsY + rows * rowH + (rows - 1) * gap + padB;
            gameL.Patch("goal_note", "w", (double)noteW); gameL.Patch("goal_note", "h", (double)noteH);
            gameL.Patch("goal_note", "x", 0.0);
            // top on the badge's top: "ml" centres on the row, so shift down by half the extra height
            gameL.Patch("goal_note", "y", (double)((noteH - badgeH) / 2f));
            gameL.Patch("goal_note", "compact", new Dictionary<string, object> { { "w", (double)noteW }, { "h", (double)noteH } });
            gameL.Patch("goal_label", "y", (double)labelY); gameL.Patch("goal_label", "h", (double)labelH);
            gameL.Patch("goal_label", "insetx", new List<object> { (double)inset, (double)inset });
            gameL.Patch("goal_label", "compact", new Dictionary<string, object> { { "y", (double)labelY } });
            // rows
            float rw = noteW - 2f * inset - 4f;
            gameL.Patch("goal_row", "anchor", "tl"); gameL.Patch("goal_row", "x", (double)(inset + 2f)); gameL.Patch("goal_row", "y", (double)rowsY);
            gameL.Patch("goal_row", "w", (double)rw); gameL.Patch("goal_row", "h", (double)(rows * rowH + (rows - 1) * gap));
            gameL.Patch("goal_row", "compact", new Dictionary<string, object> { { "w", (double)rw }, { "y", (double)rowsY }, { "h", (double)(rows * rowH + (rows - 1) * gap) } });
            var big = new Dictionary<string, object> { { "size", 22.0 }, { "line", 26.0 } };
            for (int i = 0; i < 2; i++)
            {
                string g = "g" + (i + 1);
                gameL.Patch(g, "anchor", "tl"); gameL.Patch(g, "x", 0.0); gameL.Patch(g, "y", (double)(i * (rowH + gap)));
                gameL.Patch(g, "w", (double)rw); gameL.Patch(g, "h", (double)rowH);
                gameL.Patch(g, "compact", new Dictionary<string, object> { { "w", (double)rw }, { "h", (double)rowH } });
                gameL.Patch(g + "_icon", "w", (double)icon); gameL.Patch(g + "_icon", "h", (double)icon); gameL.Patch(g + "_icon", "x", 0.0);
                gameL.Patch(g + "_icon", "compact", new Dictionary<string, object> { { "w", (double)icon }, { "h", (double)icon } });
                gameL.Patch(g + "_count", "style_over", big);
                if (icons)
                {
                    gameL.Patch(g + "_count", "x", (double)(icon + 8f)); gameL.Patch(g + "_count", "w", (double)(rw - icon - 8f));
                    gameL.Patch(g + "_count", "align", "left");
                    gameL.Patch(g + "_count", "compact", new Dictionary<string, object> { { "x", (double)(icon + 8f) }, { "w", (double)(rw - icon - 8f) }, { "h", (double)rowH } });
                }
                else
                {
                    gameL.Patch(g + "_count", "x", 0.0); gameL.Patch(g + "_count", "w", (double)rw);
                    gameL.Patch(g + "_count", "align", "center");
                    gameL.Patch(g + "_count", "compact", new Dictionary<string, object> { { "x", 0.0 }, { "w", (double)rw }, { "h", (double)rowH } });
                }
                gameL.Patch(g + "_count", "h", (double)rowH);
            }
        }

        /// <summary>Round 3: the IOU goal icon (the gen13 slip) gets "IOU" written across its middle in the engine (Nunito
        /// Black, navy, about 45% of the icon's width, turned 6 deg) so it reads at icon size. It is part of the icon's art,
        /// not reading text (object "IconArt", left out of the text-size audit).</summary>
        void IouMark(LNode icon)
        {
            if (icon == null || icon.Rt == null) return;
            var old = icon.Rt.Find("IconArt");
            bool on = false;   // round 4: the gen14 icon (iou2/02-iou-icon) carries its own large lettering
            if (!on) { if (old != null) old.gameObject.SetActive(false); return; }
            TextMeshProUGUI t;
            var st = Theme.Type("numeral_m", false);
            st.Color = Theme.C("navy"); st.StrokeW = 0f; st.Tracking = 0f;
            if (old == null)
            {
                var rt = Ui.Rect("IconArt", icon.Rt);
                t = TextKit.Make(rt, st);
                t.text = "IOU";
                t.raycastTarget = false;
            }
            else { old.gameObject.SetActive(true); t = old.GetComponent<TextMeshProUGUI>(); }
            float w = Mathf.Max(8f, icon.R.width);
            float wAt = Mathf.Max(1f, TextKit.Width("IOU", st));
            t.enableAutoSizing = false;
            t.fontSize = st.Size * 0.45f * w / wAt;
            t.alignment = TextAlignmentOptions.Center;
            t.enableWordWrapping = false;
            var trt = t.rectTransform;
            Ui.Stretch(trt);
            trt.offsetMin = new Vector2(-w, 0); trt.offsetMax = new Vector2(w, 0);
            trt.localEulerAngles = new Vector3(0, 0, 6f);
        }

        static string GoalIcon(LevelGoal g)
        {
            switch (g.Type)
            {
                case GoalType.ClearAllTiles: return "obj_iou";
                case GoalType.OpenAllCrates: return "obj_box";
                case GoalType.MakeCoins: return Theme.CoinId(g.Value);
                default: return "bill";
            }
        }

        /// <summary>Remaining count for a goal ("3", "$2"); every HUD number is a remaining count (C.2).</summary>
        string GoalRemaining(int i)
        {
            var g = levelDef.Goals[i];
            var p = level.Progress(i);
            if (g.Type == GoalType.BankCents) return Ui.Money(Math.Max(0, p.Target - Math.Min(State.Banked, p.Target)));
            return Math.Max(0, p.Target - p.Current).ToString(CultureInfo.InvariantCulture);
        }

        void RefreshHud(bool animate)
        {
            // moves pill: sky, coral at 3 or fewer; pulses once per move while low (300 ms)
            bool low = !relaxedRun && displayMoves <= 3;
            gameL.Text("moves_num", relaxedRun ? "∞" : Ui.Tab(displayMoves.ToString(CultureInfo.InvariantCulture)));
            if (low != movesLow) { gameL.SetSprite("moves", low ? "moves_pill_low" : "moves_pill"); movesLow = low; }
            if (low && lastMovesShown >= 0 && displayMoves < lastMovesShown && !Motion.Reduce)
            {
                var mp = gameL.Rt("moves");
                Tween.Run(0.3f, k => mp.localScale = Vector3.one * (1f + 0.08f * Mathf.Sin(k * Mathf.PI)), () => mp.localScale = Vector3.one, mp);
                Sfx.Tick(0);
            }
            lastMovesShown = displayMoves;
            if (mode == Mode.Level && level != null) RefreshGoalRows(animate);
            else
            {
                long best = bestOverride >= 0 ? bestOverride : Best(mode, runRules ?? Settings);
                gameL.Text("g1_count", Ui.Tab(Ui.Money((long)displayBank)));
                string label = goalLabelText;
                string withBest = label + " · best " + Ui.Money(Math.Max(best, (long)displayBank));
                var st = Theme.Type("caption", ctx.Compact);
                if (TextKit.Width(withBest, st) <= gameL["goal_label"].R.width) label = withBest;
                gameL.Text("goal_label", label);
            }
            RefreshJar();
            RefreshChange();
            bool canUndo = undoAvailable && (mode == Mode.Level ? levelPaths.Count > 0 && !levelEnded : undoState != null);
            var ub = gameL.Btn("undo");
            if (ub != null) ub.Interactable = canUndo;
            gameL.Text("undo_count", undoAvailable ? "1" : "0");
        }

        void RefreshGoalRows(bool animate)
        {
            for (int i = 0; i < goalSlots.Count && i < level.GoalCount; i++)
            {
                var r = goalSlots[i];
                var p = level.Progress(i);
                string txt = GoalRemaining(i);
                int key = txt.GetHashCode();
                var cn = gameL[r.Count];
                if (r.Shown != key)
                {
                    gameL.Text(r.Count, Ui.Tab(txt));
                    r.Text = txt;
                    if (animate && r.Shown != int.MinValue && !Motion.Reduce)
                    {
                        // count flips (scale-y 1 -> 0 -> 1 in 160 ms) and a "-1" floats in
                        var rt = cn.Rt;
                        Tween.Run(0.16f, k => rt.localScale = new Vector3(1f, Mathf.Abs(Mathf.Cos(k * Mathf.PI)), 1f), () => rt.localScale = Vector3.one, rt);
                        int was;
                        if (int.TryParse(txt, out was)) FloatText("−1", 18, Pal.Ink, FramePointOf(rt, new Vector2(0.5f, 0f)), 0.6f, 16f);
                        Sfx.Tick(2);
                        Haptic("light");
                    }
                    r.Shown = key;
                }
                if (p.Done && !r.Done)
                {
                    // PAID: the stamp slams 1.6 -> 1 with a 6 deg turn, 220 ms back-out; the count fades under it
                    var grp = gameL[r.Group];
                    var info = Theme.I("paid_stamp");
                    float sw = grp.R.width * 0.95f, sh = info != null ? sw / info.Aspect : sw * 0.6f;
                    r.Stamp = Ui.Image("PaidStamp", grp.Rt, Theme.S("paid_stamp"));
                    r.Stamp.preserveAspect = true;
                    Ui.PlaceCentre(r.Stamp.rectTransform, grp.R.width / 2f, grp.R.height / 2f, sw, sh);
                    var st = r.Stamp.rectTransform;
                    if (cn.Text != null) cn.Text.alpha = 0.35f;
                    if (animate && !Motion.Reduce)
                    {
                        Tween.Run(0.22f, k => { st.localScale = Vector3.one * Mathf.LerpUnclamped(1.6f, 1f, Ui.EaseOutBack(k, 1.4f)); st.localRotation = Quaternion.Euler(0, 0, Mathf.Lerp(-6f, 0f, k)); }, null, st);
                        Haptic("heavy");
                    }
                    else if (animate) { var img = r.Stamp; Tween.Run(0.16f, k => img.color = new Color(1, 1, 1, k), null, img); }
                }
                else if (!p.Done && cn.Text != null) cn.Text.alpha = 1f;
                r.Done = p.Done;
            }
        }

        /// <summary>Jar on the ledge: label = bills banked this level ("$3"); fill level 1..6 = savings toward the current wish
        /// (empty at nothing saved, full at the price).</summary>
        void RefreshJar()
        {
            if (gameL == null) return;
            gameL.Text("jar_label", Ui.Tab(Ui.Money((long)Mathf.Round(displayBank / 100f) * 100)));
            long saved = Progress.Savings + (long)displayBank;
            gameL.SetSprite("jar", JarLevelSprite(saved, CurrentWishPrice()));
        }

        /// <summary>jar_1 (empty) .. jar_6 (nearly full) by the share of the price saved; any saving shows coins.</summary>
        static string JarLevelSprite(long saved, long price)
        {
            int levels = 0;
            while (Theme.Has("jar_" + (levels + 1))) levels++;
            if (levels == 0) return "jar_2";
            if (saved <= 0) return "jar_1";
            float f = price > 0 ? Mathf.Clamp01(saved / (float)price) : 1f;
            int lv = 2 + Mathf.FloorToInt(f * (levels - 2) + 0.0001f);
            return "jar_" + Mathf.Clamp(lv, 2, levels);
        }

        long CurrentWishPrice()
        {
            int room = CurrentPlace();
            int idx = Progress.NextWish(room);
            if (idx < 0) for (int q = 1; q <= Campaign.RoomCount && idx < 0; q++) if (Progress.RoomUnlocked(q)) { idx = Progress.NextWish(q); room = q; }
            return idx >= 0 ? Campaign.Rooms[room - 1].items[idx].price : 0;
        }

        void JarBump()
        {
            if (Motion.Reduce) return;
            var j = gameL.Rt("jar");
            Tween.Run(0.24f, k => j.localScale = new Vector3(1f + 0.06f * Mathf.Sin(k * Mathf.PI), 1f - 0.05f * Mathf.Sin(k * Mathf.PI), 1f), () => j.localScale = Vector3.one, j);
        }

        RectTransform JarTarget() { return gameL.Rt("jar"); }
        Vector2 JarCentre() { var r = gameL["jar"].R; return r.center; }
        Vector2 MovesCentre() { var r = gameL["moves"].R; return r.center; }

        // ------------------------------------------------------------------ change meter ("65¢ toward $1")

        void RefreshChange()
        {
            int shown = Mathf.Min(changeCents, GameConfig.Dollar);
            gameL.Text("meter_label", Ui.Tab(shown + "¢") + " toward $1");
            gameL.SetValue("meter_bar", changeShown / GameConfig.Dollar);
        }

        /// <summary>The meter fills 600 ms easeOutCubic; a dollar fills it to full first, then it drops to the rest.</summary>
        void AnimateChange(bool viaFull)
        {
            float from = changeShown, to = Mathf.Min(changeCents, GameConfig.Dollar);
            Tween.Kill("change"); Tween.Kill("change2");
            if (Motion.Reduce) { changeShown = to; RefreshChange(); return; }
            if (viaFull)
                Tween.Run(0.22f, k => { changeShown = Mathf.Lerp(from, GameConfig.Dollar, Ui.EaseOutCubic(k)); RefreshChange(); },
                    () => Tween.Run(0.3f, k => { changeShown = Mathf.Lerp(GameConfig.Dollar, to, Ui.EaseOutCubic(k)); RefreshChange(); }, null, "change2", 0.12f), "change");
            else Tween.Run(0.6f, k => { changeShown = Mathf.Lerp(from, to, Ui.EaseOutCubic(k)); RefreshChange(); }, null, "change");
        }

        static int ChangeStep(int change, int sum) { return sum >= GameConfig.Dollar ? Math.Max(0, change - GameConfig.Dollar) : change + sum; }

        /// <summary>A merge made a coin: "+25¢" floats up 0.6 cell from the new coin and the meter fills.</summary>
        public void OnMergeGain(int created, Vector2 framePos)
        {
            if (created <= 0) return;
            mergeFloats++;
            lastGain = created;
            FloatText("+" + created + "¢", 20, Pal.Ink, framePos + new Vector2(0, -18f), 0.6f, 0.6f * board.Cell);
            changeCents += created;
            AnimateChange(false);
            Haptic("medium");
            Publish();
        }

        void AppendToastState(StringBuilder sb)
        {
            bool on = toastL != null && toastL["toast"].Rt.gameObject.activeSelf;
            sb.Append(",\"toast\":\"").Append(on ? Esc(LastToast) : "").Append('"');
            sb.Append(",\"lastToast\":\"").Append(Esc(LastToast)).Append("\",\"toasts\":").Append(Toasts);
        }

        void AppendHudState(StringBuilder sb)
        {
            var counts = new List<string>();
            int stamps = 0;
            if (mode == Mode.Level && level != null)
                for (int i = 0; i < goalSlots.Count && i < level.GoalCount; i++) { counts.Add("\"" + Clip(goalSlots[i].Text) + "\""); if (goalSlots[i].Stamp != null) stamps++; }
            var br = board.BoardRect;
            sb.Append(",\"hud\":{\"undo\":").Append(gameL["undo"].Active ? "true" : "false")
              .Append(",\"jar\":").Append(gameL["jar"].Active ? "true" : "false")
              .Append(",\"meter\":").Append(gameL["meter"].Active ? "true" : "false")
              .Append(",\"jarLabel\":\"").Append(Clip(gameL["jar_label"].Text.text)).Append('"')
              .Append(",\"jarSprite\":\"").Append(gameL["jar"].SpriteId).Append('"')
              .Append(",\"movesLabel\":\"").Append(Clip(gameL["moves_num"].Text.text)).Append('"')
              .Append(",\"movesLow\":").Append(movesLow ? "true" : "false")
              .Append(",\"changeLabel\":\"").Append(Clip(gameL["meter_label"].Text.text)).Append('"')
              .Append(",\"noteLabel\":\"").Append(Clip(gameL["goal_label"].Text.text)).Append('"')
              .Append(",\"goalCounts\":[").Append(string.Join(",", counts)).Append(']')
              .Append(",\"stamps\":").Append(stamps)
              .Append(",\"boardTop\":").Append(br.y.ToString("0.#", CultureInfo.InvariantCulture))
              .Append(",\"boardBottom\":").Append(br.yMax.ToString("0.#", CultureInfo.InvariantCulture)).Append('}');
        }
    }
}
