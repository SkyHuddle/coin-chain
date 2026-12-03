using System;
using System.Collections;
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
    /// Campaign layer: level play (LevelGame from Core), the auto goal card (goal_card: 1.6 s, any touch skips), the start
    /// popup (level_start, from the map only) and the Daily Deal popup (daily), the win sequence (G.4: board dims, "Well
    /// saved!" note, leftover moves become change into the jar, then the win card) and the lose sequence ("Out of moves"
    /// strip, then out_of_moves with what was left and Try Again), the Market Street map (looping street tiles, nodes on the
    /// path), autoplay and the campaign half of window.__coinchain. Every number comes from LevelGame / Core.Economy.
    /// </summary>
    public sealed partial class GameApp
    {
        LevelGame level;
        LevelDefinition levelDef;
        readonly List<int[]> levelPaths = new List<int[]>();
        int levelId;
        bool levelEnded, dailyRun, winSeq, skipReq, ribbonOn;
        ulong levelTiles;
        Coroutine endRoutine;

        // goal card (in-game entry)
        Layout goalL;
        float goalCardUntil;
        bool goalCardOn, goalCardHiding;
        public int GoalCardsShown;

        // start popup (map / Daily Deal)
        Popup startPop, dailyPop, freePop, winPop, losePop;
        string startTitle = "", startLine = "", startMoves = "";
        Action startPlay;

        // win / lose
        Economy.Earnings lastEarn;
        bool lastFirstWin;
        long savingsBeforeWin;
        int buyRoom = -1, buyIndex = -1;
        int changeDimes;
        RectTransform winDim, banner, skipCatcher, ribbon;
        readonly List<LNode> loseExtra = new List<LNode>();

        // map
        Layout mapL;
        RectTransform mapRoot, mapContent, mapView;
        CanvasGroup mapGroup;
        ScrollRect mapScroll;
        readonly Dictionary<int, RectTransform> mapNodes = new Dictionary<int, RectTransform>();
        readonly Dictionary<int, Rect> mapNodeRects = new Dictionary<int, Rect>();

        // autoplay
        readonly List<string> autoplayResults = new List<string>();
        string autoplayState = "";

        public bool RunIsCompound => mode == Mode.Level || runRules == null || runRules.IsCompound;
        bool InLevel => mode == Mode.Level && inGame;
        bool CampaignOverlay => winSeq || ribbonOn;
        string CampaignOverlayName() { return winSeq ? "winseq" : ribbonOn ? "ribbon" : ""; }
        bool Auto => !string.IsNullOrEmpty(autoplayState) && autoplayState != "done";

        // ================================================================== goal words (C.2)

        static string CoinWord(int v, int n) { string w = v == 5 ? "nickel" : v == 10 ? "dime" : v == 25 ? "quarter" : v + "¢ coin"; return n == 1 ? w : w + "s"; }

        /// <summary>Full goal phrase: "Make 3 quarters", "Save $3", "Pay 4 IOUs", "Open 3 boxes", "Streak 2 · 2 bills".</summary>
        string GoalPhrase(LevelGoal g, int target)
        {
            switch (g.Type)
            {
                case GoalType.MakeCoins: return target == 1 ? "Make a " + CoinWord(g.Value, 1) : "Make " + target + " " + CoinWord(g.Value, target);
                case GoalType.BankCents: return "Save " + Ui.Money(target);
                case GoalType.ClearAllTiles: return target == 1 ? "Pay 1 IOU" : "Pay " + target + " IOUs";
                case GoalType.OpenAllCrates: return target == 1 ? "Open 1 box" : "Open " + target + " boxes";
                default: return "Streak " + g.Value + " · " + target + (target == 1 ? " bill" : " bills");
            }
        }

        string LeftPhrase(LevelGoal g, int left)
        {
            if (g.Type == GoalType.BankCents) return Ui.Money(left) + " left";
            return left + " left";
        }

        string LevelTitle() { return dailyRun ? "Daily Deal" : practice ? "Practice" : "Level " + levelId; }

        // ================================================================== level start

        int CurrentPlace() { return Campaign.Level(Progress.NextLevel()).Room; }

        /// <summary>Start a level. <paramref name="fromPopup"/>: the start popup already showed the goals, so no goal card.</summary>
        public void StartLevel(int id, bool fromPopup)
        {
            if (Campaign.Count == 0) return;
            id = Mathf.Clamp(id, 1, Campaign.Count);
            dailyRun = false;
            practice = false;
            BeginLevel(id, Campaign.Level(id), fromPopup);
        }

        void BeginLevel(int id, LevelDefinition def, bool fromPopup)
        {
            runSuspended = false;
            if (endRoutine != null) { StopCoroutine(endRoutine); endRoutine = null; }
            winSeq = ribbonOn = false;
            levelId = id;
            levelDef = def;
            level = LevelGame.Start(levelDef);
            levelTiles = level.State.TileMask;
            levelPaths.Clear();
            levelEnded = false;
            mode = Mode.Level;
            runRules = new RuleSettings();
            Cfg = level.Config;
            En = level.Enumerator;
            State = level.State;
            seed = (ulong)(uint)levelDef.Seed;
            debugRun = false;
            bestOverride = -1;
            movesLeft = displayMoves = level.MovesLeft;
            bars = maxStreak = 0;
            changeCents = 0; changeShown = 0f;
            relaxedRun = false;
            runOver = pendingBar = newBestLast = false;
            displayBank = 0;
            undoState = null;
            undoAvailable = true;
            Log.Clear();
            Log.Mode = dailyRun ? "daily" : "level" + id;
            Log.Seed = seed;
            Log.Rules = (dailyRun ? "daily " + DailyDay() : "level " + id) + " | " + Cfg;
            Log.StartedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            ClearFx();
            HideAllPopups();
            ClearWinFx();
            EndTutorial();
            bool fromOther = !inGame;
            inGame = true;
            screenName = "game";
            if (fromOther) FadeTo(gameGroup); else { gameRoot.gameObject.SetActive(true); gameGroup.alpha = 1f; }
            fxLayer.gameObject.SetActive(true);
            PlaceBoard();
            board.Rebuild(!Auto);
            lastSettleTime = idleSince = Time.realtimeSinceStartup;
            ConfigureHud();
            RefreshHud(false);
            if (!Auto && !fromPopup) ShowGoalCard();
            else HideGoalCard(true);
            if (!Auto) BeginTutorial(fromPopup ? 0.2f : 1.75f);
            TrimBackgrounds();
            Publish();
        }

        void RestartLevel()
        {
            if (board.Busy || pendingBar) return;
            if (dailyRun) StartDaily(); else if (practice) StartPractice(); else StartLevel(levelId, false);
        }

        // ------------------------------------------------------------------ Daily Deal (E.9): today's board as a level

        LevelDefinition DailyDef()
        {
            var cfg = new RuleSettings().ToConfig();
            var en = new MoveEnumerator(cfg, new Topology(cfg.Width, cfg.Height, false));
            var s = Rules.NewGame(cfg, DailySeed(), en);
            var d = new LevelDefinition
            {
                Id = 0, Room = CurrentPlace(), Number = 0, Width = cfg.Width, Height = cfg.Height,
                Weights = new[] { 35, 30, 25, 10 }, Seed = (int)(DailySeed() % int.MaxValue), MaxChain = 6,
                Bar = BarRule.AnySum, Payout = StreakPayout.Linear,
                Goals = new[] { LevelGoal.Bank(Economy.DailyTarget) }, MoveLimit = Economy.DailyMoves, Star2 = 1, Star3 = 2,
            };
            d.SetBoard(cfg.Width, cfg.Height, s.Cells, 0, 0, 0);
            return d;
        }

        void StartDaily()
        {
            dailyRun = true;
            practice = false;
            BeginLevel(0, DailyDef(), true);
        }

        // ================================================================== goal card (E.5; screens2 goal_card)

        void BuildGoalCard()
        {
            goalL = NewLayout("goal_card", overlayLayer, false);
            goalL.Root.name = "GoalCard";
            // round 3: the card is the HUD's Goals sticky note ("note": texture, curled corner, its own shadow), scaled
            // uniformly to 300 pt wide (never stretched); no tape; the whole card turns 1.5 deg over a 35% scrim
            // round 4: the gen14 1.5:1 goal note (keyed edge to edge, no tape, no baked margin) when shipped
            string noteId = Theme.Has("note150") ? "note150" : "note";
            goalL.Patch("gcard", "sprite", noteId);
            goalL.SetSprite("gcard", noteId);
            goalL.Patch("gcard", "rotate", -1.5);
            var ni = Theme.I(noteId);
            float noteW = 300f, noteH = ni != null ? Mathf.Round(noteW / ni.Aspect) : 196f;
            goalL.Patch("gcard", "w", (double)noteW); goalL.Patch("gcard", "h", (double)noteH);
            goalL.Patch("gcard", "compact", new Dictionary<string, object> { { "w", (double)noteW }, { "h", (double)noteH } });
            goalL.Patch("scrim", "fill", new Dictionary<string, object> { { "color", "navy" }, { "opacity", 0.35 } });
            if (goalL["scrim"].Img != null) goalL["scrim"].Img.color = Theme.C("navy", 0.35f);
            goalL.Patch("gc_title", "style_over", new Dictionary<string, object> { { "size", 24.0 }, { "line", 28.0 } });
            foreach (var r in new[] { "gc_r1", "gc_r2" })
            {
                goalL.Patch(r + "_icon", "w", 36.0); goalL.Patch(r + "_icon", "h", 36.0);
                goalL.Patch(r + "_text", "x", 46.0);
                goalL.Patch(r, "h", 36.0);
            }
            goalL.Relayout();
            var g = Ui.Group(goalL.Root.gameObject);
            g.blocksRaycasts = false;
            g.interactable = false;
            goalL.Root.gameObject.SetActive(false);
        }

        /// <summary>The goal card slaps onto the board (scale 1.1 -> 1, rotation -6 -> -2 deg, 240 ms) over a 25% scrim; it
        /// leaves after 1.6 s or on the first touch by peeling up (200 ms).</summary>
        void ShowGoalCard()
        {
            GoalCardsShown++;
            goalL.Text("gc_title", LevelTitle());
            int n = level.GoalCount;
            for (int i = 0; i < 2; i++)
            {
                string row = "gc_r" + (i + 1);
                goalL.Show(row, i < n);
                if (i >= n) continue;
                var g = levelDef.Goals[i];
                goalL.SetSprite(row + "_icon", GoalIcon(g));
                IouMark(goalL[row + "_icon"]);
                goalL[row + "_icon"].Img.preserveAspect = true;
                goalL.Text(row + "_text", GoalPhrase(g, level.Progress(i).Target));
            }
            // round 3 metrics inside the note's own aspect (300 x ~196 pt): title 24 at the top, rows 36 pt on one icon column
            // with a 12 pt gap, the moves line under them; one goal sits midway between the title and the moves line
            float noteH = goalL["gcard"].R.height;
            // the title box starts 15 pt down so the "Level 12" ink starts about 20 pt under the paper's top edge
            const float titleY = 15f, titleH = 28f, rowH = 36f, gap = 12f, movesH = 18f;
            float movesY = noteH - 22f - movesH;
            goalL.Patch("gc_title", "y", (double)titleY); goalL.Patch("gc_title", "h", (double)titleH);
            if (n > 1)
            {
                float y0 = titleY + titleH + 14f;
                goalL.Patch("gc_r1", "y", (double)y0);
                goalL.Patch("gc_r2", "y", (double)(y0 + rowH + gap));
                movesY = Mathf.Max(movesY, y0 + 2f * rowH + gap + 8f);
            }
            else goalL.Patch("gc_r1", "y", (double)Mathf.Round((titleY + titleH + movesY - rowH) / 2f));
            goalL.Patch("gc_moves", "anchor", "tc"); goalL.Patch("gc_moves", "y", (double)movesY); goalL.Patch("gc_moves", "h", (double)movesH);
            goalL.Text("gc_moves", level.MovesLeft + " moves");
            goalL.Relayout();
            goalCardHiding = false;
            goalCardOn = true;
            goalL.Root.gameObject.SetActive(true);
            goalL.Root.SetAsLastSibling();
            goalCardUntil = Time.unscaledTime + 1.6f;
            var grp = Ui.Group(goalL.Root.gameObject);
            var card = goalL.Rt("gcard");
            var scrim = goalL["scrim"].Img;
            float rot = -goalL["gcard"].F("rotate");
            grp.alpha = 0f;
            Tween.Run(Motion.D(0.24f), k =>
            {
                grp.alpha = Ui.EaseOutCubic(k);
                if (!Motion.Reduce)
                {
                    card.localScale = Vector3.one * Mathf.LerpUnclamped(1.1f, 1f, Ui.EaseOutBack(k, 1.4f));
                    card.localEulerAngles = new Vector3(0, 0, Mathf.Lerp(rot + 4f, rot, Ui.EaseOutCubic(k)));
                }
            }, () => { grp.alpha = 1f; card.localScale = Vector3.one; card.localEulerAngles = new Vector3(0, 0, rot); }, grp);
        }

        /// <summary>Dismiss the goal card (after 1.6 s, on the first touch anywhere, or at once).</summary>
        void HideGoalCard(bool now)
        {
            if (goalL == null || !goalL.Root.gameObject.activeSelf) { goalCardOn = false; return; }
            var grp = Ui.Group(goalL.Root.gameObject);
            var card = goalL.Rt("gcard");
            if (now) { Tween.Kill(grp); goalCardHiding = false; goalCardOn = false; goalL.Root.gameObject.SetActive(false); card.localScale = Vector3.one; return; }
            if (goalCardHiding) return;
            goalCardHiding = true;
            Tween.Kill(grp);
            float a0 = grp.alpha;
            Vector2 p0 = card.anchoredPosition;
            Tween.Run(Motion.D(0.2f), k =>
            {
                grp.alpha = a0 * (1f - Ui.EaseInCubic(k));
                if (!Motion.Reduce) card.anchoredPosition = p0 + new Vector2(0, 40f * Ui.EaseInCubic(k));
            }, () => { goalCardHiding = false; goalCardOn = false; goalL.Root.gameObject.SetActive(false); card.anchoredPosition = p0; grp.alpha = 1f; }, grp);
        }

        bool GoalCardOn => goalCardOn && !goalCardHiding;

        void UpdateGoalCard()
        {
            if (!GoalCardOn) return;
            bool touched = Input.GetMouseButtonDown(0) || (Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began);
            if (Time.unscaledTime >= goalCardUntil || touched) HideGoalCard(false);
        }

        // ================================================================== start popups (map / Daily Deal / Free Play)

        void BuildCampaignPopups()
        {
            startPop = MakePopup("Start", "level_start", p =>
            {
                p.L.Show("bg", false);
                foreach (var id in new[] { "n9", "n10", "n11", "n12", "n13", "n13_pulse", "n14", "header", "map_level" }) p.L.Show(id, false);
                Wire(p.L, "play", "Play", () => { var a = startPlay; ShowPopup(startPop, false); a?.Invoke(); });
            });
            dailyPop = MakePopup("Start", "daily", p =>
            {
                p.Name = "Start";
                Wire(p.L, "play", "Play", () => { var a = startPlay; ShowPopup(dailyPop, false); a?.Invoke(); });
            });
            freePop = MakePopup("FreePlay", "freeplay", p =>
            {
                Wire(p.L, "play", "FreePlayGo", () => { ShowPopup(freePop, false); Progress.SetCoach(Coach.ModesUnlocked); StartRun(Mode.Endless); });
                Wire(p.L, "resume", "ResumeRun", () => { ShowPopup(freePop, false); ResumeRun(); });
                var seg = p.L["seg"];
                if (seg.Button != null) Destroy(seg.Button);
                var sc = seg.Rt.gameObject.AddComponent<UiSegmented>();
                sc.Node = seg; sc.A = p.L["seg_a"]; sc.B = p.L["seg_b"];
                sc.Get = () => Settings.Relaxed ? 1 : 0;
                sc.Set = v => { Settings.Relaxed = v == 1; Settings.Save(); };
            });
            winPop = MakePopup("Win", "win", p =>
            {
                Wire(p.L, "continue", "WinPrimary", OnWinPrimary);
                // the scraps around the jar read as debris (owner review): only the confetti burst stays
                foreach (var id in new[] { "conf0", "conf1", "conf2", "conf3" }) { p.L.Patch(id, "hidden", true); p.L.Show(id, false); }
                var next = p.L.Add(new Dictionary<string, object> { { "id", "next" }, { "type", "button" }, { "variant", "tertiary" }, { "size", "text" }, { "label", "Next level" }, { "parent", "card.face" }, { "anchor", "tc" }, { "y", 436.0 }, { "w", 160.0 }, { "compact", new Dictionary<string, object> { { "y", 400.0 } } } }, p.L["card"]);
                next.Rt.name = "WinNext";
                next.Button.OnClick = OnWinNext;
            });
            losePop = MakePopup("Lose", "out_of_moves", p =>
            {
                Wire(p.L, "retry", "TryAgain", () => { HidePopupNow(losePop); RestartLevel(); });
                Wire(p.L, "home", "LoseHome", () => { HidePopupNow(losePop); ShowHome(true); });
                p.L.Patch("missing", "sprite", "strip_left");
                p.L.SetSprite("missing", "strip_left");
                // the quarter by the jar is gone: the "1 left" strip already says what is missing (owner review)
                p.L.Patch("hero_coin", "hidden", true);
                p.L.Show("hero_coin", false);
                p.L.Patch("hero", "x", 0.0);
            });
            // win fx: the board dims, a full-screen skip catcher
            winDim = Ui.Image("WinDim", overlayLayer, Art.White, Theme.C("navy", 0f)).rectTransform;
            winDim.anchorMin = winDim.anchorMax = new Vector2(.5f, .5f);
            winDim.sizeDelta = new Vector2(8000, 8000);
            winDim.gameObject.SetActive(false);
            var sc2 = Ui.Image("SkipCatcher", topLayer, Art.White, new Color(1, 1, 1, 0), true);
            skipCatcher = sc2.rectTransform;
            skipCatcher.anchorMin = skipCatcher.anchorMax = new Vector2(.5f, .5f);
            skipCatcher.sizeDelta = new Vector2(8000, 8000);
            var sk = skipCatcher.gameObject.AddComponent<UiButton>();
            sk.PressScale = 1f;
            sk.OnClick = () => skipReq = true;
            var cap = Ui.Rect("SkipCaption", skipCatcher);
            cap.anchorMin = cap.anchorMax = new Vector2(.5f, .5f);
            var cst = Theme.Type("caption", false);
            cst.Color = Color.white; cst.StrokeW = 1.5f; cst.StrokeColor = Theme.C("navy");
            var ct = TextKit.Make(cap, cst);
            ct.text = "Tap to skip";
            ct.alignment = TextAlignmentOptions.Center;
            cap.sizeDelta = new Vector2(200, 20);
            skipCatcher.gameObject.SetActive(false);
        }

        /// <summary>Fill a start popup's goal note: one row per goal (icon + phrase); one goal sits in the note's middle.</summary>
        void FillGoalNote(Layout L, LevelDefinition def, LevelGame tmp, List<string> phrases)
        {
            int n = def.Goals.Length;
            for (int i = 0; i < 2; i++)
            {
                string row = "gn_r" + (i + 1);
                L.Show(row, i < n);
                if (i >= n) continue;
                var g = def.Goals[i];
                int target = tmp.Progress(i).Target;
                phrases.Add(GoalPhrase(g, target));
                L.SetSprite(row + "_icon", GoalIcon(g));
                IouMark(L[row + "_icon"]);
                L[row + "_icon"].Img.preserveAspect = true;
                L.Text(row + "_text", GoalPhrase(g, target));
            }
            FitGoalNote(L, n);
        }

        /// <summary>The goal note fits its rows (24 pt padding, rows 16 apart); what follows moves up with it.</summary>
        void FitGoalNote(Layout L, int rows)
        {
            const float pad = 24f, rowH = 40f, gap = 16f;
            float h = pad * 2 + rows * rowH + (rows - 1) * gap;
            float designed = (float)Convert.ToDouble(L["gnote"].E0["h"], CultureInfo.InvariantCulture);
            if (ctx.Compact && L["gnote"].E0.ContainsKey("compact") && ((Dictionary<string, object>)L["gnote"].E0["compact"]).ContainsKey("h"))
                designed = (float)Convert.ToDouble(((Dictionary<string, object>)L["gnote"].E0["compact"])["h"], CultureInfo.InvariantCulture);
            float d = designed - h;
            L.Patch("gnote", "h", (double)h);
            L.Patch("gn_r1", "y", (double)pad);
            L.Patch("gn_r2", "y", (double)(pad + rowH + gap));
            foreach (var id in new[] { "moves", "play" })
            {
                var n = L[id];
                if (n == null) continue;
                L.Patch(id, "y", (double)((float)Convert.ToDouble(n.E0["y"], CultureInfo.InvariantCulture) - d));
            }
            L.Patch("card", "h", (double)((float)Convert.ToDouble(L["card"].E0["h"], CultureInfo.InvariantCulture) - d));
            L.Relayout();
        }

        void OpenStartPopup(int id)
        {
            var def = Campaign.Level(id);
            var tmp = LevelGame.Start(def);
            var phrases = new List<string>();
            var L = startPop.L;
            FillGoalNote(L, def, tmp, phrases);
            startTitle = "Level " + id;
            startLine = string.Join(" · ", phrases);
            startMoves = def.MoveLimit + " moves";
            Title(L, startTitle);
            L.Text("moves", startMoves);
            startPlay = () => StartLevel(id, true);
            ShowPopup(startPop, true);
        }

        void OpenDailyPopup()
        {
            var def = DailyDef();
            var tmp = LevelGame.Start(def);
            var phrases = new List<string>();
            var L = dailyPop.L;
            int target = tmp.Progress(0).Target;
            phrases.Add(GoalPhrase(def.Goals[0], target));
            L.Text("gn_r1_text", phrases[0]);
            bool paid = Progress.DailyPaidToday(DailyDay());
            L.Text("gn_r2_text", paid ? "Already saved today" : "Pays a " + Ui.Money(Economy.DailyBonus) + " bonus");
            FitGoalNote(L, 2);
            L.Text("subtitle", DateTime.Now.ToString("dddd d MMMM", CultureInfo.InvariantCulture));
            int hours = Mathf.Max(1, Mathf.CeilToInt((float)(DateTime.Today.AddDays(1) - DateTime.Now).TotalHours));
            L.Text("moves", def.MoveLimit + " moves · new deal in " + hours + " h");
            startTitle = "Daily Deal";
            startLine = "Today's deal: " + string.Join(" · ", phrases);
            startMoves = def.MoveLimit + " moves";
            startPlay = StartDaily;
            ShowPopup(dailyPop, true);
        }

        /// <summary>The designed Free Play popup (best, moves limit, Play). Not on the launcher path: the launcher starts Free
        /// Play directly as before (behaviour kept); reachable with ?screen=freeplay.</summary>
        void OpenFreePlayPopup()
        {
            long best = Best(Mode.Endless, Settings);
            freePop.L.Text("best_text", "Best " + Ui.Money(best));
            // "Resume run · $x" when a Free Play run was left via Home (kept for this session)
            freePop.L.Show("resume", runSuspended);
            if (runSuspended) freePop.L.Text("resume", "Resume run · " + Ui.Money(State.Banked));
            foreach (var s in freePop.Root.GetComponentsInChildren<UiSegmented>(true)) s.Refresh();
            ShowPopup(freePop, true);
        }

        /// <summary>A goal turned done during the commit animation: the PAID stamp slams on its row (G.4).</summary>
        public void OnGoalComplete(int index)
        {
            if (!InLevel) return;
            Sfx.Chime(1);
            RefreshGoalRows(true);
        }

        // ================================================================== moves

        bool CommitLevelChain(int[] path, long dragMs)
        {
            var values = new int[path.Length];
            for (int i = 0; i < path.Length; i++) values[i] = State.Cells[path[i]];
            MoveResult res;
            string reason;
            if (!level.TryPlayPath(path, trace, out res, out reason)) { Toast(reason, 1.4f); return false; }
            levelPaths.Add(path);
            HideGoalCard(false);
            OnTutorialMove(path, res);
            movesLeft = level.MovesLeft;
            displayMoves = movesLeft;
            if (res.Sum == GameConfig.Dollar) { bars++; pendingBar = true; }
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
            board.PlayCommit(path, trace, JarTarget(), banked => OnBarArrive(banked, streak, 0), OnSettled);
            RefreshHud(false);
            Publish();
            return true;
        }

        void UndoLevel()
        {
            if (!undoAvailable || levelPaths.Count == 0 || board.Busy || pendingBar || levelEnded) return;
            bool lastWasBar = Log.Entries.Count > 0 && Log.Entries[Log.Entries.Count - 1].Sum == GameConfig.Dollar;
            var keep = levelPaths.GetRange(0, levelPaths.Count - 1);
            level = LevelGame.Start(levelDef);
            MoveResult r;
            string reason;
            int b = 0, ms = 0, ch = 0;
            foreach (var p in keep) { level.TryPlayPath(p, null, out r, out reason); if (r.Sum == GameConfig.Dollar) b++; ms = Math.Max(ms, r.Streak); ch = ChangeStep(ch, r.Sum); }
            changeCents = ch;
            changeShown = Mathf.Min(ch, GameConfig.Dollar);
            levelPaths.Clear();
            levelPaths.AddRange(keep);
            State = level.State;
            En = level.Enumerator;
            movesLeft = displayMoves = level.MovesLeft;
            bars = b;
            maxStreak = ms;
            displayBank = State.Banked;
            undoAvailable = false;
            if (lastWasBar) PlayerPrefs.SetInt("lifetime_bars", Mathf.Max(0, PlayerPrefs.GetInt("lifetime_bars", 0) - 1));
            for (int i = Log.Entries.Count - 1; i >= 0; i--) if (!Log.Entries[i].Undone) { Log.Entries[i].Undone = true; break; }
            Log.Undos++;
            PlaceBoard();
            board.Rebuild(false);
            ConfigureHud();
            RefreshHud(false);
            Toast("Undone. One undo per try.", 2f);
            Publish();
        }

        /// <summary>Called when the board has settled (and any bill has landed): win / lose.</summary>
        void CheckLevelEnd()
        {
            if (levelEnded || board.Busy || pendingBar || level == null) return;
            if (level.Status == LevelStatus.Playing) return;
            levelEnded = true;
            runOver = true;
            displayMoves = level.MovesLeft;
            EndTutorial();
            RefreshHud(false);
            savingsBeforeWin = Progress.Savings;
            if (level.Status == LevelStatus.Won)
            {
                bool first;
                if (practice) { first = false; lastEarn = new Economy.Earnings(); }
                else if (dailyRun)
                {
                    first = !Progress.DailyPaidToday(DailyDay());
                    lastEarn = new Economy.Earnings { Pay = first ? Economy.LevelPay(1) : 0, Bills = first ? Economy.DailyBonus : 0 };
                    if (first) { Progress.Earn(lastEarn.Total); Progress.SetDailyPaid(DailyDay()); }
                }
                else lastEarn = Progress.RecordWin(levelId, State.Banked, level.MovesLeft, out first);
                lastFirstWin = first;
                endRoutine = StartCoroutine(WinSequence());
            }
            else endRoutine = StartCoroutine(LoseSequence());
            Publish();
        }

        // ================================================================== win sequence (G.4 win table) + card (E.6)

        IEnumerator Hold(float seconds)
        {
            float t = 0f;
            while (t < seconds && !skipReq) { t += Time.unscaledDeltaTime; yield return null; }
        }

        void ClearWinFx()
        {
            if (banner != null) Destroy(banner.gameObject);
            banner = null;
            if (ribbon != null) Destroy(ribbon.gameObject);
            ribbon = null;
            if (winDim != null) winDim.gameObject.SetActive(false);
            if (skipCatcher != null) skipCatcher.gameObject.SetActive(false);
            if (fxLayer != null) foreach (Transform c in fxLayer) if (c.name == "ChangeDime") Destroy(c.gameObject);
        }

        /// <summary>A paper note slapped onto the board centre (note_big, title type), rotated; used for "Well saved!".</summary>
        RectTransform PaperNote(string name, string text, float w, float rot)
        {
            var info = Theme.I("note_big");
            float h = info != null ? w / info.Aspect : w * 0.96f;
            var br = board.BoardRect;
            var root = Ui.Rect(name, topLayer);
            Ui.PlaceCentre(root, br.center.x, br.center.y, w, h);
            root.localEulerAngles = new Vector3(0, 0, -rot);
            var shId = "note_big__float";
            if (Theme.Has(shId))
            {
                float pad = Theme.I(shId).Pad * w / info.BodyW;
                var sh = Ui.Image("Shadow", root, Theme.S(shId), Theme.C("navy"));
                Ui.PlaceCentre(sh.rectTransform, w / 2f + Theme.E("float").Dx, h / 2f + Theme.E("float").Dy, w + 2 * pad, h + 2 * pad);
            }
            var img = Ui.Image("Paper", root, Theme.S("note_big"));
            Ui.Stretch(img.rectTransform);
            var trt = Ui.Rect("Text", root);
            var st = Theme.Type("hero", ctx.Compact);
            var t = TextKit.Make(trt, st);
            t.text = text;
            t.alignment = TextAlignmentOptions.Center;
            Ui.PlaceCentre(trt, w / 2f, h * 0.55f, w, st.Line * 1.4f);
            return root;
        }

        IEnumerator WinSequence()
        {
            winSeq = true;
            skipReq = false;
            changeDimes = 0;
            bool shortSeq = !dailyRun && levelId <= 2;                       // L1-L2: no moves-to-change beat
            bool quick = Auto;
            if (!quick)
            {
                skipCatcher.gameObject.SetActive(true);
                skipCatcher.SetAsLastSibling();
                yield return Hold(0.25f);
                // board dims 25%
                winDim.gameObject.SetActive(true);
                winDim.SetAsFirstSibling();
                var dimImg = winDim.GetComponent<Image>();
                Tween.Run(0.2f, k => dimImg.color = Theme.C("navy", 0.25f * k), null, dimImg);
                yield return Hold(0.1f);
                // "Well saved!" slaps onto the board (scale 1.3 -> 1, -8 -> -3 deg)
                banner = PaperNote("WellSaved", "Well saved!", 260f, 3f);
                Sfx.Chime(2);
                Haptic("success");
                var brt = banner;
                var bg = Ui.Group(brt.gameObject);
                if (!Motion.Reduce) Tween.Run(0.28f, k => { if (brt != null) { brt.localScale = Vector3.one * Mathf.LerpUnclamped(1.3f, 1f, Ui.EaseOutBack(k, 1.4f)); brt.localEulerAngles = new Vector3(0, 0, Mathf.Lerp(8f, 3f, k)); } }, null, brt);
                else { bg.alpha = 0f; Tween.Run(0.2f, k => { if (bg != null) bg.alpha = k; }, null, bg); }
                yield return Hold(Motion.Reduce ? 0.6f : 1.0f);
                if (banner != null && !skipReq)
                {
                    Vector2 p0 = brt.anchoredPosition;
                    Tween.Run(0.25f, k => { if (brt != null) { if (!Motion.Reduce) { brt.anchoredPosition = p0 + new Vector2(0, -220f * Ui.EaseInCubic(k)); brt.localEulerAngles = new Vector3(0, 0, 3f - 10f * k); } bg.alpha = 1f - k; } }, null, brt);
                }
                yield return Hold(0.25f);
                if (banner != null) { Destroy(banner.gameObject); banner = null; }
                // moves become change: each leftover move leaves the pill as a dime that arcs into the jar
                int left = level.MovesLeft;
                if (!shortSeq && lastFirstWin && !dailyRun && left > 0 && gameL["jar"].Active)
                {
                    for (int i = 0; i < left && !skipReq; i++)
                    {
                        displayMoves = left - i - 1;
                        RefreshHud(false);
                        if (i < 12) StartCoroutine(FlyDime());
                        changeDimes++;
                        yield return Hold(0.09f);
                    }
                    yield return Hold(0.5f);
                    if (!skipReq) FloatText("+" + Ui.Money(lastEarn.Change, true), 24, Theme.C("green_ink"), JarCentre() + new Vector2(0, -70f), 0.9f);
                    yield return Hold(0.4f);
                }
            }
            if (lastFirstWin && !dailyRun) displayMoves = 0;          // the leftover moves became change
            RefreshHud(false);
            ClearWinFx();
            winSeq = false;
            ShowWinCard(quick);
            endRoutine = null;
        }

        IEnumerator FlyDime()
        {
            float d = board.Cell * 0.68f * 0.6f;
            var img = Ui.Sprite("ChangeDime", fxLayer, "coin_10", 0, 0, d, d);
            var rt = img.rectTransform;
            Vector2 a = MovesCentre(), b = JarCentre() + new Vector2(0, -10f);
            Vector2 ctrl = new Vector2((a.x + b.x) / 2f + 40f, Mathf.Min(a.y, b.y) - 60f);
            float t = 0f, dur = 0.45f;
            while (t < dur && img != null)
            {
                t += Time.unscaledDeltaTime;
                float k = Ui.EaseInOutCubic(Mathf.Clamp01(t / dur)), u = 1f - k;
                Vector2 p = u * u * a + 2f * u * k * ctrl + k * k * b;
                rt.anchoredPosition = new Vector2(p.x, -p.y);
                yield return null;
            }
            if (img != null) Destroy(img.gameObject);
            Sfx.Clink(10);
            JarBump();
        }

        /// <summary>Win card: jar hero filled to the savings toward the wish, amount counts up 0.8 s (easeOutCubic), the
        /// breakdown, the wish row (bar fills 600 ms), one primary button (Continue, or "Buy &lt;wish&gt;" with a text
        /// "Next level").</summary>
        void ShowWinCard(bool quick)
        {
            var L = winPop.L;
            Title(L, dailyRun || practice ? LevelTitle() + " done" : LevelTitle() + " complete");
            var e = lastEarn;
            var parts = new List<string>();
            if (practice) parts.Add("Practice · no savings");
            else if (dailyRun)
            {
                if (lastFirstWin) { parts.Add("Pay " + Ui.Money(e.Pay)); parts.Add("Bonus " + Ui.Money(e.Bills)); }
                else parts.Add("Already saved today");
            }
            else
            {
                parts.Add("Pay " + Ui.Money(e.Pay));
                if (lastFirstWin) { parts.Add("Bills " + Ui.Money(e.Bills)); parts.Add("Change " + Ui.Money(e.Change, true)); }
                else parts.Add("replay");
            }
            L.Text("breakdown", string.Join(" · ", parts));
            int room = Progress.AnyAffordable(out int ar, out int ai) ? ar : (dailyRun ? CurrentPlace() : levelDef.Room);
            int idx = ar > 0 ? ai : Progress.NextWish(room);
            if (idx < 0) { room = CurrentPlace(); idx = Progress.NextWish(room); }
            buyRoom = room; buyIndex = idx;
            bool afford = false;
            L.Show("wish", idx >= 0);
            long price = 0;
            if (idx >= 0)
            {
                var it = Campaign.Rooms[room - 1].items[idx];
                price = it.price;
                afford = Progress.CanBuy(room, it);
                L.SetSprite("wish_thumb", WishThumb(room, idx));
                L["wish_thumb"].Img.preserveAspect = true;
                L.Text("wish_name", it.name);
                long before = Math.Min(it.price, savingsBeforeWin), after = Math.Min(it.price, Progress.Savings);
                L.Text("wish_price", Ui.Money(Math.Min(Progress.Savings, it.price)) + " of " + Ui.Money(it.price));
                L.SetValue("wish_bar", before / (float)Math.Max(1, it.price));
                if (!quick && !Motion.Reduce)
                    Tween.Run(0.6f, k => L.SetValue("wish_bar", Mathf.Lerp(before, after, Ui.EaseOutCubic(k)) / Math.Max(1, it.price)), null, "wishbar", 1.2f);
                else L.SetValue("wish_bar", after / (float)Math.Max(1, it.price));
            }
            // hero: the jar at the fill of the savings toward that wish (the full hero jar once it is affordable)
            L.SetSprite("hero", afford && Theme.Has("jar_hero") ? "jar_hero" : JarLevelSprite(Progress.Savings, price));
            L.Patch("hero", "w", null);
            // the jar's paper band carries the new savings total
            var hero = L["hero"];
            if (heroBand == null)
            {
                var brt = Ui.Rect("BandAmount", hero.Rt);
                heroBand = TextKit.Make(brt, Theme.Type("heading", ctx.Compact));
                heroBand.alignment = TextAlignmentOptions.Center;
            }
            Ui.PlaceCentre(heroBand.rectTransform, hero.R.width / 2f, hero.R.height * (L["hero"].SpriteId == "jar_hero" ? 0.53f : 0.52f), hero.R.width, 24f);
            // round 2: no number on the jar on this card (the "+$x" line and the wish row already say it)
            heroBand.text = "";
            bool guidedFirst = !Progress.HomeSeen && afford;
            bool last = !dailyRun && levelId >= Campaign.Count;
            if (practice) afford = false;
            bool showNext = false;
            if (afford)
            {
                L.Text("continue", "Buy " + Campaign.Rooms[room - 1].items[idx].name.ToLowerInvariant());
                showNext = !guidedFirst && !dailyRun;
                L.Text("next", last ? "Home" : "Next level");
            }
            else L.Text("continue", dailyRun || last || practice ? "Home" : "Continue");
            L.Show("next", showNext);
            float cardH = ctx.Compact ? 436f : 472f;
            L.Patch("card", "h", showNext ? (double)(cardH + 60f) : (object)null);
            L.Relayout();
            winAfford = afford;
            ShowPopup(winPop, true);
            long total = e.Total;
            winAmountFinal = "+" + Ui.Money(total);
            if (quick || Motion.Reduce) L.Text("amount", "+" + Ui.Money(total));
            else
            {
                L.Text("amount", "+" + Ui.Money(0));
                Tween.Run(0.8f, k => L.Text("amount", "+" + Ui.Money((long)Mathf.Round(total * Ui.EaseOutCubic(k)))), () => L.Text("amount", "+" + Ui.Money(total)), "winamount", 0.3f);
            }
            if (!quick) { StartCoroutine(BurstLater(hero)); Sfx.Chime(3); }
            winPrimaryText = L["continue"].Label.Text.text;
            Publish();
        }

        TMPro.TextMeshProUGUI heroBand;

        IEnumerator BurstLater(LNode hero)
        {
            yield return new WaitForSecondsRealtime(Motion.D(0.3f));
            if (hero != null && hero.Rt != null && winPop.Open) Burst(FramePointOf(hero.Rt, new Vector2(0.5f, 0.12f)), winPop.Root);
        }

        /// <summary>gen13 win burst: ten pieces (coins, folded bills, paper) fly out of the jar mouth in a 120 deg upward fan,
        /// 300-500 pt/s, gravity 1500 pt/s2, spin 180-540 deg/s, 0.8 s life with a 0.2 s fade (design/gen13/mock_win.py).
        /// Nothing stays around the jar. Off with Reduce motion.</summary>
        void Burst(Vector2 mouth, RectTransform parent)
        {
            if (Motion.Reduce) return;
            confettiBursts++;
            // (sprite, launch angle from up, speed factor, size pt, spin deg/s) as in mock_win.py
            float[,] P = { { 1, -38, 1.00f, 40, 260 }, { 2, 46, 0.95f, 37, -340 }, { 3, -72, 0.80f, 55, 200 }, { 4, 70, 0.85f, 50, -220 },
                           { 5, -12, 1.10f, 25, 420 }, { 6, 18, 1.05f, 23, -380 }, { 7, -55, 1.15f, 22, 300 }, { 8, 32, 1.20f, 20, -460 },
                           { 5, 85, 0.70f, 20, 520 }, { 6, -88, 0.72f, 21, -500 } };
            for (int i = 0; i < P.GetLength(0); i++)
            {
                string id = "burst_" + ((int)P[i, 0]).ToString("00");
                var info = Theme.I(id);
                if (info == null) continue;
                float size = P[i, 3], w = info.Aspect >= 1 ? size : size * info.Aspect, h = info.Aspect >= 1 ? size / info.Aspect : size;
                var img = Ui.Sprite("BurstPiece", parent, id, mouth.x, mouth.y, w, h);
                var rt = img.rectTransform;
                float ang = P[i, 1] * Mathf.Deg2Rad, sp = 420f * P[i, 2], spin = P[i, 4];
                Vector2 v = new Vector2(Mathf.Sin(ang) * sp, -Mathf.Cos(ang) * sp);
                if (UnityEngine.Random.value < 0.5f) rt.localScale = new Vector3(-1, 1, 1);
                Vector2 p0 = mouth;
                const float life = 0.8f;
                Tween.Run(life, k =>
                {
                    if (img == null) return;
                    float t = k * life;
                    Vector2 p = p0 + v * t + new Vector2(0, 0.5f * 1500f * t * t);
                    rt.anchoredPosition = new Vector2(p.x, -p.y);
                    rt.localEulerAngles = new Vector3(0, 0, -spin * t);
                    img.color = new Color(1, 1, 1, t < life - 0.2f ? 1f : 1f - (t - (life - 0.2f)) / 0.2f);
                }, () => { if (img != null) Destroy(img.gameObject); });
            }
        }
        bool winAfford;
        string winPrimaryText = "", winAmountFinal = "";

        void OnWinPrimary()
        {
            HidePopupNow(winPop);
            if (winAfford && buyRoom > 0 && buyIndex >= 0) { ShowHome(true); OpenBuyCard(buyRoom, buyIndex, !Progress.HomeSeen || !Progress.CoachDone(Coach.FirstWish)); return; }
            ContinueAfterWin();
        }

        void OnWinNext() { HidePopupNow(winPop); ContinueAfterWin(); }

        /// <summary>Continue: straight into the next level (1 tap, D.1); Daily / last level: home.</summary>
        void ContinueAfterWin()
        {
            if (dailyRun || practice || levelId >= Campaign.Count) { practice = false; ShowHome(true); return; }
            StartLevel(levelId + 1, false);
        }

        // ================================================================== lose (E.7 / G.4)

        IEnumerator LoseSequence()
        {
            ribbonOn = !Auto;
            if (!Auto)
            {
                if (!Motion.Reduce)
                {
                    var mp = gameL.Rt("moves");
                    Tween.Run(0.3f, k => mp.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(k * Mathf.PI * 4f) * 6f * (1f - k)), () => mp.localRotation = Quaternion.identity, "movesShake");
                }
                yield return new WaitForSecondsRealtime(0.3f);
                // "Out of moves" strip: the coral title tab across the board, slides in
                var br = board.BoardRect;
                ribbon = Ui.Rect("OutOfMoves", topLayer);
                Ui.PlaceCentre(ribbon, br.center.x, br.center.y, ctx.W + 40f, 64f);
                ribbon.localEulerAngles = new Vector3(0, 0, 2f);
                var tab = Ui.Image("Tape", ribbon, Theme.S("tab_coral"));
                tab.type = Image.Type.Sliced;
                tab.pixelsPerUnitMultiplier = Theme.I("tab_coral") != null ? Theme.I("tab_coral").BodyH / (64f * Theme.Scale) : 1f;
                Ui.Stretch(tab.rectTransform);
                var trt = Ui.Rect("Title", ribbon);
                Ui.Stretch(trt);
                var t = TextKit.Make(trt, Theme.Type("title", ctx.Compact));
                t.text = "Out of moves";
                t.alignment = TextAlignmentOptions.Center;
                var rr = ribbon;
                var rg = Ui.Group(rr.gameObject);
                if (!Motion.Reduce) Tween.Run(0.3f, k => { if (rr != null) rr.anchoredPosition = new Vector2(Mathf.Lerp(-ctx.W, br.center.x, Ui.EaseOutCubic(k)), rr.anchoredPosition.y); }, null, rr);
                else { rg.alpha = 0f; Tween.Run(0.2f, k => { if (rg != null) rg.alpha = k; }, null, rg); }
                Haptic("light");
                yield return new WaitForSecondsRealtime(1.2f);
                if (ribbon != null) Destroy(ribbon.gameObject);
                ribbon = null;
            }
            ribbonOn = false;
            ShowLoseCard();
            endRoutine = null;
        }

        /// <summary>Out of moves card: coral tab, the jar with a few coins, "So close!", the "left to go" strip(s) naming what
        /// was missing, Try Again (one tap), Home. The strip pulses softly once.</summary>
        void ShowLoseCard()
        {
            var L = losePop.L;
            Title(L, "Out of moves");
            L.SetSprite("hero", Theme.Has("jar_2") ? "jar_2" : "jar_1");
            // round 3: the low jar is as tall as the win card's jar (144 pt, compact 112); the rest moves down to make room
            float d = ctx.Compact ? 16f : 32f;
            L.Patch("hero", "h", (double)(ctx.Compact ? 112f : 144f));
            L.Patch("headline", "y", (double)((ctx.Compact ? 144f : 160f) + d));
            L.Patch("missing", "y", (double)((ctx.Compact ? 192f : 208f) + d));
            L.Relayout();
            foreach (var n in loseExtra) L.Remove(n);
            loseExtra.Clear();
            var missing = new List<int>();
            for (int i = 0; i < level.GoalCount; i++) if (!level.Progress(i).Done) missing.Add(i);
            if (missing.Count == 0) missing.Add(0);
            for (int m = 0; m < missing.Count && m < 2; m++)
            {
                int i = missing[m];
                var p = level.Progress(i);
                var g = levelDef.Goals[i];
                int left = g.Type == GoalType.BankCents ? (int)Math.Max(0, p.Target - Math.Min(State.Banked, p.Target)) : p.Target - p.Current;
                if (m == 0)
                {
                    L.SetSprite("missing_icon", GoalIcon(g));
                    IouMark(L["missing_icon"]);
                    L["missing_icon"].Img.preserveAspect = true;
                    L.Text("missing_text", LeftPhrase(g, left));
                }
                else
                {
                    // a second missing goal: a second strip under the first
                    var e = Layout.Clone(L["missing"].E0);
                    e["id"] = "missing2";
                    e["y"] = (double)(L["missing"].F("y") + 52f);
                    e["rotate"] = -1.0;
                    e.Remove("compact");
                    var kids = (List<object>)e["children"];
                    var row = (Dictionary<string, object>)kids[0];
                    row["id"] = "missing2_row";
                    var rk = (List<object>)row["children"];
                    ((Dictionary<string, object>)rk[0])["id"] = "missing2_icon";
                    ((Dictionary<string, object>)rk[0])["sprite"] = GoalIcon(g);
                    ((Dictionary<string, object>)rk[1])["id"] = "missing2_text";
                    ((Dictionary<string, object>)rk[1])["text"] = LeftPhrase(g, left);
                    var n = L.Add(e, L["card"]);
                    loseExtra.Add(n);
                    IouMark(L["missing2_icon"]);
                }
            }
            float extra = missing.Count > 1 ? 52f : 0f;
            L.Patch("retry", "y", (double)((ctx.Compact ? 272f : 288f) + extra + d));
            L.Patch("home", "y", (double)((ctx.Compact ? 348f : 364f) + extra + d));
            L.Patch("card", "h", (double)((ctx.Compact ? 424f : 448f) + extra + d));
            L.Relayout();
            ShowPopup(losePop, true);
            if (!Motion.Reduce)
            {
                var strip = L.Rt("missing");
                Tween.Run(1.2f, k => strip.localScale = Vector3.one * (1f + 0.03f * Mathf.Sin(k * Mathf.PI * 2f)), () => strip.localScale = Vector3.one, strip, 0.4f);
            }
            Publish();
        }

        // ================================================================== map (E.4: Market Street)

        void BuildMap()
        {
            mapL = NewLayout("map", viewLayer, true);
            mapRoot = mapL.Root;
            mapRoot.name = "Map";
            mapGroup = Ui.Group(mapRoot.gameObject);
            foreach (var id in new[] { "bg", "n9", "n10", "n11", "n12", "n13", "n13_pulse", "n14" }) mapL.Show(id, false);
            Wire(mapL, "back", "Back", () => ShowHome(true));
            Wire(mapL, "map_level", "MapPlay", () => { int id = Progress.AllBeaten() ? Campaign.Count : Progress.NextLevel(); OpenStartPopup(id); });
            mapView = Ui.Stretch(Ui.Rect("Street", mapRoot));
            mapView.SetAsFirstSibling();
            mapView.gameObject.AddComponent<RectMask2D>();
            var hit = mapView.gameObject.AddComponent<Image>();
            hit.color = new Color(1, 1, 1, 0);
            mapContent = Ui.Rect("Content", mapView);
            mapScroll = mapView.gameObject.AddComponent<ScrollRect>();
            mapScroll.viewport = mapView;
            mapScroll.content = mapContent;
            mapScroll.horizontal = false;
            mapScroll.scrollSensitivity = 40;
            mapScroll.movementType = ScrollRect.MovementType.Clamped;
            // a soft fade under the Level button so nodes do not peek out from under it
            mapFade = Ui.Image("BottomFade", mapRoot, Art.GradientUp, Theme.C("navy", 0.38f));
            mapFade.transform.SetSiblingIndex(mapView.GetSiblingIndex() + 1);
            mapFadeTop = Ui.Image("TopFade", mapRoot, Art.GradientUp, Theme.C("navy", 0.3f));
            mapFadeTop.rectTransform.localScale = new Vector3(1, -1, 1);
            mapFadeTop.transform.SetSiblingIndex(mapView.GetSiblingIndex() + 1);
            mapRoot.gameObject.SetActive(false);
        }

        UnityEngine.UI.Image mapFade, mapFadeTop;

        float TileH => ctx.W / TileAspect;
        float TileAspect { get { var b = Theme.B(Theme.MapTiles.Length > 0 ? Theme.MapTiles[0] : null); return b != null ? b.W / (float)b.H : 0.4613f; } }
        int TileCount => Mathf.CeilToInt(Campaign.Count * Theme.MapSpacing + 1.6f);
        float StripH => TileCount * TileH;

        /// <summary>Level n sits (n - 0.5) x spacing tile heights above the strip's bottom (plus half a tile), on the path's
        /// centre line at that height (measured per tile by the importer) with a small zigzag.</summary>
        List<Vector2> roadPts;
        List<float> roadLen;

        /// <summary>The strip's road centre line (from each tile's measured / supplied path), bottom to top, with arc length.</summary>
        void BuildRoad()
        {
            roadPts = new List<Vector2>();
            roadLen = new List<float>();
            for (int t = 0; t < TileCount; t++)                      // from the bottom
            {
                int fromTop = TileCount - 1 - t;
                var bg = Theme.B(Theme.MapTiles[t % Theme.MapTiles.Length]);
                int n = bg != null && bg.Path != null ? bg.Path.Length : 0;
                for (int k = n - 1; k >= 0; k--)
                {
                    float y = fromTop * TileH + (k + 0.5f) / n * TileH;
                    roadPts.Add(new Vector2(bg.Path[k] * ctx.W, y));
                }
            }
            float acc = 0f;
            for (int i = 0; i < roadPts.Count; i++) { if (i > 0) acc += (roadPts[i] - roadPts[i - 1]).magnitude; roadLen.Add(acc); }
        }

        Vector2 NodePos(int id)
        {
            if (roadPts != null && roadPts.Count > 1)
            {
                // level n at (0.6 + (n - 0.5) x spacing) tile heights of road length from the strip's bottom
                float s = (0.6f + (id - 0.5f) * Theme.MapSpacing) * TileH;
                int i = roadLen.BinarySearch(s);
                if (i < 0) i = ~i;
                i = Mathf.Clamp(i, 1, roadPts.Count - 1);
                float seg = roadLen[i] - roadLen[i - 1];
                return Vector2.Lerp(roadPts[i - 1], roadPts[i], seg > 0 ? (s - roadLen[i - 1]) / seg : 0f);
            }
            float fromBottom = (0.6f + (id - 0.5f) * Theme.MapSpacing) * TileH;
            float y = StripH - fromBottom;
            int tileFromTop = Mathf.Clamp(Mathf.FloorToInt(y / TileH), 0, TileCount - 1);
            int tileFromBottom = TileCount - 1 - tileFromTop;
            var bg = Theme.B(Theme.MapTiles[tileFromBottom % Theme.MapTiles.Length]);
            float local = (y - tileFromTop * TileH) / TileH;
            float cx = 0.5f;
            if (bg != null && bg.Path != null && bg.Path.Length > 0)
            {
                float fi = local * bg.Path.Length - 0.5f;
                int i0 = Mathf.Clamp(Mathf.FloorToInt(fi), 0, bg.Path.Length - 1), i1 = Mathf.Clamp(i0 + 1, 0, bg.Path.Length - 1);
                cx = Mathf.Lerp(bg.Path[i0], bg.Path[i1], Mathf.Clamp01(fi - i0));
            }
            float zig = Theme.MapZigzag * Mathf.Sin(id * 1.7f);
            return new Vector2((cx + zig) * ctx.W, y);
        }

        void RebuildMap()
        {
            foreach (Transform c in mapContent) Destroy(c.gameObject);
            mapNodes.Clear();
            mapSigns.Clear();
            mapNodeRects.Clear();
            int n = Campaign.Count;
            mapContent.anchorMin = mapContent.anchorMax = new Vector2(0, 1);
            mapContent.pivot = new Vector2(0, 1);
            mapContent.sizeDelta = new Vector2(ctx.W, StripH);
            BuildRoad();
            // street tiles, looping 1 2 3 1 2 3 ... from the bottom
            for (int t = 0; t < TileCount; t++)
            {
                int fromTop = TileCount - 1 - t;
                var img = Ui.Rect("Tile" + t, mapContent).gameObject.AddComponent<RawImage>();
                img.texture = Theme.Background(Theme.MapTiles[t % Theme.MapTiles.Length]);
                img.raycastTarget = false;
                Ui.Place(img.rectTransform, 0, fromTop * TileH, ctx.W, TileH + 0.5f);
            }
            var signs = Ui.Stretch(Ui.Rect("Signs", mapContent));
            var nodes = Ui.Stretch(Ui.Rect("Nodes", mapContent));
            int current = Progress.AllBeaten() ? -1 : Progress.NextLevel();
            for (int room = 1; room <= Campaign.RoomCount; room++) PlaceSign(signs, room);
            for (int id = 1; id <= n; id++)
            {
                string st = id == current ? "current" : Progress.Beaten(id) ? "done" : Progress.Unlocked(id) ? "open" : "locked";
                mapNodes[id] = MapNode(nodes, id, NodePos(id), st);
            }
            mapL.Text("map_level", Progress.AllBeaten() ? "Level " + Campaign.Count : "Level " + Progress.NextLevel());
            var lb = mapL["map_level"].R;
            Ui.Place(mapFade.rectTransform, 0, lb.y - 70f, ctx.W, ctx.H - (lb.y - 70f));
            var hd = mapL["header"].R;
            mapClearTop = hd.yMax; mapClearBottom = lb.y;
            float fh = hd.yMax + 60f;
            mapFadeTop.rectTransform.pivot = new Vector2(0, 0);
            mapFadeTop.rectTransform.anchorMin = mapFadeTop.rectTransform.anchorMax = new Vector2(0, 1);
            mapFadeTop.rectTransform.anchoredPosition = new Vector2(0, 0);
            mapFadeTop.rectTransform.sizeDelta = new Vector2(ctx.W, fh);
        }

        /// <summary>The place's sign on a post beside the path at its first level (gen12 street sign, place name in enamel type).</summary>
        void PlaceSign(RectTransform parent, int room)
        {
            int first = Campaign.FirstLevelOfRoom(room);
            var p = NodePos(first);
            var info = Theme.I("street_sign");
            float w = 150f, h = info != null ? w / info.Aspect : 90f;
            bool left = p.x > ctx.W / 2f;
            float x = left ? Mathf.Max(w / 2f + 8f, p.x - 120f) : Mathf.Min(ctx.W - w / 2f - 8f, p.x + 120f);
            var root = Ui.Rect("PlaceSign" + room, parent);
            Ui.PlaceCentre(root, x, p.y + 10f, w, h);
            mapSigns[root] = new Rect(x - w / 2f, p.y + 10f - h / 2f, w, h);
            var shId = "street_sign__paper";
            if (Theme.Has(shId))
            {
                float pad = Theme.I(shId).Pad * w / info.BodyW;
                var sh = Ui.Image("Shadow", root, Theme.S(shId), Theme.C("navy"));
                Ui.PlaceCentre(sh.rectTransform, w / 2f + 1f, h / 2f + 2f, w + 2 * pad, h + 2 * pad);
            }
            Ui.Stretch(Ui.Image("Sign", root, Theme.S("street_sign")).rectTransform);
            var trt = Ui.Rect("Name", root);
            var st = Theme.Type("label_enamel", ctx.Compact);
            var t = TextKit.Make(trt, st);
            t.text = Campaign.RoomName(room);
            t.alignment = TextAlignmentOptions.Center;
            t.enableAutoSizing = false;
            Ui.PlaceCentre(trt, w / 2f, h * 0.26f, w - 16f, st.Line);
        }

        /// <summary>Map node (64 pt, hit 72): done = the place's metal with a PAID stamp; current = 80 pt white node with a
        /// pulse ring (1.6 s loop) and the "You are here" tab; locked = grey with a padlock; open = metal, no stamp.</summary>
        RectTransform MapNode(Transform p, int id, Vector2 pos, string state)
        {
            bool cur = state == "current";
            float d = cur ? 80f : 64f;
            var root = Ui.Rect("Node" + id, p);
            Ui.PlaceCentre(root, pos.x, pos.y, d, d);
            mapNodeRects[id] = new Rect(pos.x - d / 2f, pos.y - d / 2f, d, d);
            int place = (id - 1) / Campaign.LevelsPerRoom;
            string metal = place == 0 ? "node_copper" : place == 1 ? "node_silver" : place == 2 ? "node_quarter" : "node_bill";
            string sprite = state == "locked" ? "node_locked" : cur ? "node_current" : metal;
            if (cur)
            {
                var ring = Ui.Image("PulseRing", root, Theme.S("node_pulse"), new Color(1, 1, 1, 0.6f));
                Ui.PlaceCentre(ring.rectTransform, d / 2f, d / 2f, 104, 104);
                if (!Motion.Reduce) StartCoroutine(PulseRing(ring.rectTransform));
            }
            var shId = sprite + "__control";
            if (Theme.Has(shId))
            {
                float pad = Theme.I(shId).Pad * d / Theme.I(sprite).BodyH;
                var sh = Ui.Image("Shadow", root, Theme.S(shId), Theme.C("navy"));
                Ui.PlaceCentre(sh.rectTransform, d / 2f, d / 2f + 3f, d + 2 * pad, d + 2 * pad);
            }
            var face = Ui.Image("Face", root, Theme.S(sprite));
            face.raycastTarget = true;
            Ui.PlaceCentre(face.rectTransform, d / 2f, d / 2f, d, d);
            // one number style (owner review): Nunito Black, ink on light nodes, white with a soft shadow on copper / bill
            var nrt = Ui.Rect("Num", root);
            var nst = Theme.Type(cur ? "title" : "numeral_m", ctx.Compact);
            bool darkNode = state != "locked" && !cur && (metal == "node_copper" || metal == "node_bill");
            if (darkNode) { nst.Color = Color.white; nst.StrokeW = 1.5f; nst.StrokeColor = Theme.C("navy"); }
            var num = TextKit.Make(nrt, nst);
            num.text = id.ToString(CultureInfo.InvariantCulture);
            num.alignment = TextAlignmentOptions.Midline;
            Ui.PlaceCentre(nrt, d / 2f, d / 2f, d, d);
            var b = root.gameObject.AddComponent<UiButton>();
            b.Bg = face;
            b.PressScale = 0.92f;
            var hit = Ui.Image("Hit", root, Art.White, new Color(1, 1, 1, 0), true);
            Ui.PlaceCentre(hit.rectTransform, d / 2f, d / 2f, Mathf.Max(72f, d), Mathf.Max(72f, d));
            hit.transform.SetAsFirstSibling();
            if (state == "locked")
            {
                var lk = Ui.Image("Padlock", root, Theme.S("node_padlock"));
                lk.preserveAspect = true;
                Ui.PlaceCentre(lk.rectTransform, d - 6f, d - 6f, 24, 24);
                b.OnClick = () => { Toast("Unlocks after level " + (id - 1), 1.6f); var rt = root; Vector2 p0 = rt.anchoredPosition; if (!Motion.Reduce) Tween.Run(0.3f, k => rt.anchoredPosition = p0 + new Vector2(Mathf.Sin(k * 40f) * 6f * (1f - k), 0), () => rt.anchoredPosition = p0, rt); };
            }
            else
            {
                if (state == "done")
                {
                    // finished (round 2): a primary-green badge with a thin white ring and a white tick at the lower right
                    var ring = Ui.Image("Done", root, Art.Circle, Color.white);
                    Ui.PlaceCentre(ring.rectTransform, d - 8f, d - 8f, 24f, 24f);
                    var dot = Ui.Image("Badge", ring.rectTransform, Art.Circle, Theme.C("green"));
                    Ui.PlaceCentre(dot.rectTransform, 12f, 12f, 20f, 20f);
                    // the tick: two white strokes (Nunito has no check glyph)
                    var shortArm = Ui.Image("TickShort", ring.rectTransform, Art.RoundRect, Color.white);
                    shortArm.type = Image.Type.Sliced; shortArm.pixelsPerUnitMultiplier = 13f / 1.3f;
                    Ui.PlaceCentre(shortArm.rectTransform, 8.6f, 14.0f, 7f, 2.6f);
                    shortArm.rectTransform.localEulerAngles = new Vector3(0, 0, -45f);
                    var longArm = Ui.Image("TickLong", ring.rectTransform, Art.RoundRect, Color.white);
                    longArm.type = Image.Type.Sliced; longArm.pixelsPerUnitMultiplier = 13f / 1.3f;
                    Ui.PlaceCentre(longArm.rectTransform, 13.8f, 11.8f, 11f, 2.6f);
                    longArm.rectTransform.localEulerAngles = new Vector3(0, 0, 50f);
                }
                if (cur)
                {
                    var info = Theme.I("here_tab");
                    float tw = 128f, th = info != null ? tw / info.Aspect : 40f;
                    // a small tag on the node's side, 8 pt away, its pointer toward the node (owner review)
                    var cst = Theme.Type("caption", ctx.Compact);
                    float tw2 = TextKit.Width("You are here", cst) + 20f, th2 = 28f;
                    bool leftSide = pos.x + d / 2f + 8f + 8f + tw2 > ctx.W - 8f;
                    var tab = Ui.Rect("YouAreHere", root);
                    float tcx = leftSide ? -8f - 8f - tw2 / 2f : d + 8f + 8f + tw2 / 2f;
                    Ui.PlaceCentre(tab, tcx, d / 2f, tw2, th2);
                    var bi = Theme.I("tag_body");
                    var body = Ui.Image("Tag", tab, Theme.S("tag_body"));
                    body.type = UnityEngine.UI.Image.Type.Sliced;
                    if (bi != null) body.pixelsPerUnitMultiplier = bi.BodyH / (th2 * Theme.Scale);
                    Ui.Stretch(body.rectTransform);
                    var ptr = Ui.Image("Pointer", tab, Theme.S("tag_pointer"));
                    Ui.PlaceCentre(ptr.rectTransform, leftSide ? tw2 + 5f : -5f, th2 / 2f, 16f, 10f);
                    ptr.rectTransform.localEulerAngles = new Vector3(0, 0, leftSide ? 90f : -90f);
                    var hrt = Ui.Rect("Text", tab);
                    var ht = TextKit.Make(hrt, cst);
                    ht.text = "You are here";
                    ht.alignment = TextAlignmentOptions.Center;
                    Ui.PlaceCentre(hrt, tw2 / 2f, th2 / 2f, tw2, th2);
                }
                b.OnClick = () => OpenStartPopup(id);
            }
            return root;
        }

        IEnumerator PulseRing(RectTransform rt)
        {
            var img = rt.GetComponent<Image>();
            while (rt != null && rt.gameObject.activeInHierarchy)
            {
                float k = Mathf.Repeat(Time.unscaledTime, 1.6f) / 1.6f;
                rt.localScale = Vector3.one * Mathf.Lerp(0.92f, 1.12f, k);
                img.color = new Color(1, 1, 1, 0.6f * (1f - k * 0.8f));
                yield return null;
            }
        }

        float mapClearTop, mapClearBottom;
        readonly Dictionary<RectTransform, Rect> mapSigns = new Dictionary<RectTransform, Rect>();

        /// <summary>Round 2: nodes fade to 0 across the last 40 pt before they pass under the title tab or the Level button.</summary>
        void UpdateMapNodeFade()
        {
            if (mapRoot == null || !mapRoot.gameObject.activeInHierarchy || mapContent == null) return;
            float scroll = mapContent.anchoredPosition.y;
            var items = new List<KeyValuePair<RectTransform, Rect>>();
            foreach (var kv in mapNodes) if (kv.Value != null) items.Add(new KeyValuePair<RectTransform, Rect>(kv.Value, mapNodeRects[kv.Key]));
            foreach (var kv in mapSigns) if (kv.Key != null) items.Add(kv);
            foreach (var kv in items)
            {
                var rt = kv.Key;
                Rect r = kv.Value;
                float top = r.y - scroll, bottom = r.yMax - scroll;
                float a = Mathf.Min(Mathf.Clamp01((top - mapClearTop) / 40f), Mathf.Clamp01((mapClearBottom - bottom) / 40f));
                if (startPop != null && startPop.Open) a = 0f;   // round 3: no nodes peek out beside the level start popup
                var g = rt.GetComponent<CanvasGroup>();
                if (g == null) g = rt.gameObject.AddComponent<CanvasGroup>();
                g.alpha = a;
                g.blocksRaycasts = a > 0.5f;
            }
        }

        void ShowMap()
        {
            if (inGame) LeaveGame();
            HideAllPopups();
            FadeTo(mapGroup);
            screenName = "map";
            RebuildMap();
            int cur = Progress.AllBeaten() ? Campaign.Count : Progress.NextLevel();
            // round 2: the current node at about 45% of the screen height
            float viewH = ctx.H;
            float y = NodePos(cur).y - viewH * 0.45f;
            float max = Mathf.Max(0f, StripH - viewH);
            mapContent.anchoredPosition = new Vector2(0, Mathf.Clamp(y, 0f, max));
            UpdateMapNodeFade();
            TrimBackgrounds();
            Publish();
        }

        // ================================================================== autoplay (debug hook)

        /// <summary>?autoplay=1[&amp;from=1&amp;to=60&amp;speed=8]: play each level's stored Calibration.Solution through the real
        /// game (validation, animation, goals, win card, savings) at high speed, recording the outcome per level.</summary>
        IEnumerator Autoplay(int from, int to, float speed)
        {
            autoplayState = "running";
            Time.timeScale = speed;
            for (int id = from; id <= to; id++)
            {
                if (!Progress.Unlocked(id)) { autoplayResults.Add("{\"id\":" + id + ",\"error\":\"locked\",\"highest\":" + Progress.Highest + "}"); break; }
                long s0 = Progress.Savings;
                StartLevel(id, false);
                yield return null;
                var sol = levelDef.Calibration != null ? levelDef.Calibration.Solution : null;
                string err = "";
                if (sol == null || sol.Length == 0) err = "no solution";
                else
                {
                    foreach (var p in sol)
                    {
                        while (board.Busy || pendingBar) yield return null;
                        if (level.Status != LevelStatus.Playing) break;
                        if (!CommitLevelChain(p, 0)) { err = "path rejected: " + string.Join("-", Array.ConvertAll(p, x => x.ToString())); break; }
                        yield return null;
                    }
                    float t0 = Time.realtimeSinceStartup;
                    while ((board.Busy || pendingBar || (!levelEnded && level.Status != LevelStatus.Playing)) && Time.realtimeSinceStartup - t0 < 10f) yield return null;
                    float t1 = Time.realtimeSinceStartup;
                    while (levelEnded && !winPop.Open && !losePop.Open && Time.realtimeSinceStartup - t1 < 3f) yield return null;
                }
                long delta = Progress.Savings - s0;
                var e = lastEarn;
                autoplayResults.Add("{\"id\":" + id + ",\"status\":\"" + level.Status + "\",\"movesLeft\":" + level.MovesLeft + ",\"moves\":" + level.MovesUsed
                                    + ",\"banked\":" + State.Banked + ",\"pay\":" + e.Pay + ",\"bills\":" + e.Bills + ",\"change\":" + e.Change + ",\"savingsDelta\":" + delta
                                    + ",\"card\":\"" + Esc(winAmountFinal) + "\",\"highest\":" + Progress.Highest + (err.Length > 0 ? ",\"error\":\"" + err + "\"" : "") + "}");
                Publish();
                yield return new WaitForSecondsRealtime(0.05f);
            }
            Time.timeScale = 1f;
            HideAllPopups();
            autoplayState = "done";
            Publish();
        }

        void HideCampaignOverlays()
        {
            ClearWinFx();
            ribbonOn = false;
            winSeq = false;
        }

        void AppendCampaignState(StringBuilder sb)
        {
            sb.Append(",\"savings\":").Append(Progress.Savings).Append(",\"earned\":").Append(Progress.Earned);
            sb.Append(",\"highest\":").Append(Progress.Highest);
            sb.Append(",\"nextLevel\":").Append(Progress.NextLevel());
            sb.Append(",\"beaten\":").Append(Progress.BeatenCount());
            sb.Append(",\"homeSeen\":").Append(Progress.HomeSeen ? "true" : "false");
            sb.Append(",\"migratedFrom\":").Append(Progress.MigratedFrom).Append(",\"migratedStars\":").Append(Progress.MigratedStars);
            sb.Append(",\"loadNote\":\"").Append(Esc(Progress.LoadNote)).Append('"');
            sb.Append(",\"bought\":[");
            for (int r = 1; r <= Campaign.RoomCount; r++) { if (r > 1) sb.Append(','); sb.Append(Progress.RoomBought(r)); }
            sb.Append(']');
            sb.Append(",\"payTable\":[");
            for (int r = 0; r < 4; r++) { if (r > 0) sb.Append(','); sb.Append(Economy.LevelPay(r * 15 + 1)); }
            sb.Append(']');
            sb.Append(",\"lastEarn\":{\"pay\":").Append(lastEarn.Pay).Append(",\"bills\":").Append(lastEarn.Bills).Append(",\"change\":").Append(lastEarn.Change)
              .Append(",\"total\":").Append(lastEarn.Total).Append(",\"first\":").Append(lastFirstWin ? "true" : "false").Append('}');
            sb.Append(",\"autoplay\":\"").Append(autoplayState).Append('"');
            sb.Append(",\"autoplayResults\":[").Append(string.Join(",", autoplayResults)).Append(']');
            sb.Append(",\"goalCard\":").Append(GoalCardOn ? "true" : "false").Append(",\"goalCards\":").Append(GoalCardsShown);
            var W = winPop.L;
            sb.Append(",\"winCard\":{\"title\":\"").Append(Esc(W["tab_title"].Text.text)).Append("\",\"amount\":\"").Append(Esc(winAmountFinal.Length > 0 ? winAmountFinal : W["amount"].Text.text)).Append("\",\"breakdown\":\"").Append(Esc(W["breakdown"].Text.text))
              .Append("\",\"primary\":\"").Append(Esc(winPrimaryText)).Append("\",\"next\":").Append(W["next"].Active ? "true" : "false")
              .Append(",\"wish\":\"").Append(Esc(W["wish_name"].Text.text + " " + W["wish_price"].Text.text)).Append("\",\"dimes\":").Append(changeDimes)
              .Append(",\"hero\":\"").Append(W["hero"].SpriteId).Append("\"}");
            bool startOpen = startPop.Open || dailyPop.Open;
            sb.Append(",\"startPopup\":\"").Append(startOpen ? Esc(startTitle + " | " + startLine + " | " + startMoves) : "").Append('"');
            if (mapScroll != null) sb.Append(",\"mapScrollY\":").Append(mapContent.anchoredPosition.y.ToString("0.#", CultureInfo.InvariantCulture)).Append(",\"mapNodes\":").Append(mapNodes.Count);
            if (InLevel && level != null)
            {
                sb.Append(",\"level\":").Append(levelId).Append(",\"daily\":").Append(dailyRun ? "true" : "false");
                sb.Append(",\"levelStatus\":\"").Append(level.Status).Append('"');
                sb.Append(",\"goals\":[");
                for (int i = 0; i < level.GoalCount; i++)
                {
                    var p = level.Progress(i);
                    if (i > 0) sb.Append(',');
                    sb.Append("{\"cur\":").Append(p.Current).Append(",\"target\":").Append(p.Target).Append(",\"done\":").Append(p.Done ? "true" : "false")
                      .Append(",\"phrase\":\"").Append(Esc(GoalPhrase(levelDef.Goals[i], p.Target))).Append("\"}");
                }
                sb.Append(']');
                sb.Append(",\"crates\":").Append(Rules.PopCount(State.CrateMask)).Append(",\"tiles\":").Append(Rules.PopCount(State.TileMask));
            }
        }
    }
}
