using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using CoinChain.Core;
using UnityEngine;

namespace CoinChain.Game
{
    /// <summary>
    /// Design comparison hook (?scene=&lt;screen&gt;, one of the 19 screens2 layouts): drives the real game into that screen's
    /// state (a level built from the layout's board cells and goals, a real selection, the real coach, the real popups),
    /// then applies the screen's layout file on top of the live layout - geometry patches, texts, labels, bar values,
    /// toggle states - so Tools/webgl-check.mjs (phase "design") compares the engine's rendering of the same content with
    /// design/screens2/render. Animations are held still. Not reachable in normal play; it changes no rule.
    /// </summary>
    public sealed partial class GameApp
    {
        public static readonly string[] DesignScenes =
        {
            "gameplay", "gameplay_select", "gameplay_valid", "gameplay_blockers", "tutorial", "goal_card", "toast",
            "win", "out_of_moves", "pause", "restart_confirm", "home", "wishlist", "buy_wish", "settings", "daily", "freeplay",
            "map", "level_start",
        };

        /// <summary>screens2 placeholder ids -> the shipped (gen12) sprite for the same wish.</summary>
        static readonly Dictionary<string, string> SpriteAlias = new Dictionary<string, string>
        {
            { "wish_plant", "wish_lights" }, { "wish_espresso", "wish_sign" }, { "wish_record_player", "wish_counter" },
            { "wish_armchair", "wish_floor" }, { "wish_bicycle", "wish_plants" }, { "icon_check", "paid_stamp_flat" },
        };

        string sceneName = "";
        /// <summary>Elements whose sprite the game chooses (gen12 replacements, the jar by savings): not reset to the layout's id.</summary>
        static readonly string[] KeepSprite = { "card", "sheet", "gcard", "missing", "savings", "hero", "jar", "bg" };

        static bool MiniJsonEq(object a, object b) { return CoinChain.Core.MiniJson.Write(a, false) == CoinChain.Core.MiniJson.Write(b, false); }
        public bool SceneMode => sceneName.Length > 0;

        IEnumerator StartScene(string name)
        {
            sceneName = name;
            Motion.Reduce = false;
            Progress.DesignScene(12, 640, new[] { "1:lights", "1:sign" });
            // the extra check scenes (home_all, place2-4) have no screens2 layout of their own
            var doc = Array.IndexOf(DesignScenes, name) >= 0 ? Layout.DocElements(name) : new Dictionary<string, Dictionary<string, object>>();
            bool play = doc.ContainsKey("board");
            if (play)
            {
                StartDesignLevel(name, doc);
                yield return null;
                yield return new WaitForSecondsRealtime(0.5f);
                HideGoalCard(true);
                EndTutorial();
            }
            switch (name)
            {
                case "gameplay_select": SelectCells(doc, false); break;
                case "gameplay_valid": SelectCells(doc, true); break;
                case "tutorial":
                    {
                        var lit = Cells(doc["board"], "lit");
                        board.ShowCoach(lit, true, true);
                        // hold the hand where three of the five lit coins are reached (the layout's selection)
                        board.FreezeCoachT = 1.4f * (Cells(doc["board"], "select").Length - 1) / (lit.Length - 1) - 0.12f;
                        ShowCoachLine("x", true);
                        Authored(coachL, Layout.DocElements(name));
                        break;
                    }
                case "goal_card": ShowGoalCard(); goalCardUntil = float.MaxValue; Authored(goalL, doc); break;
                case "toast":
                    State.HotCell = 3 * State.Topo.Width + 2;
                    board.SetHot(State.HotCell);
                    changeCents = 90; changeShown = 90; RefreshChange();
                    Toast((string)doc["toast_text"]["text"], 100000f);
                    break;
                case "win":
                    lastEarn = new Economy.Earnings { Pay = 100, Bills = 300, Change = 40 };
                    lastFirstWin = true;
                    ShowWinCard(true);
                    Authored(winPop.L, doc);
                    Title(winPop.L, "Level 12 complete");
                    winPop.L.Show("next", false);
                    break;
                case "out_of_moves": State.Banked = 200; ShowLoseCard(); Authored(losePop.L, doc); Title(losePop.L, "Out of moves"); break;
                case "pause": OpenPause(); Authored(pausePop.L, doc); break;
                case "restart_confirm": Confirm("x", "x", "x", null); Authored(confirmPop.L, doc); break;
                case "home": ShowHome(false); break;
                case "home_afford":
                    // round 3 check: the armchair is affordable ($8.20 saved): the tag shows its green "Buy" chip
                    Progress.DesignScene(12, 820, new[] { "1:lights", "1:sign" });
                    ShowHome(false);
                    break;
                case "home_all":
                    // round 2 check: every My Place wish bought (gen13 mock-home2-placed)
                    Progress.DesignScene(12, 640, new[] { "1:lights", "1:sign", "1:counter", "1:floor", "1:plants" });
                    ShowHome(false);
                    break;
                case "place2": case "place3": case "place4":
                    {
                        // later places (not a screens2 screen): two wishes bought, the next one tagged
                        int room = name[5] - '0';
                        var R = Campaign.Rooms[room - 1];
                        var order = new List<int>(); for (int i = 0; i < R.items.Length; i++) order.Add(i);
                        order.Sort((a, b) => R.items[a].price.CompareTo(R.items[b].price));
                        Progress.DesignScene(15 * (room - 1) + 3, 500, new[] { room + ":" + R.items[order[0]].id, room + ":" + R.items[order[4]].id });
                        ShowHome(false);
                        break;
                    }
                case "wishlist":
                    Progress.DesignScene(12, 820, new[] { "1:lights", "1:sign" });
                    ShowHome(false);
                    OpenWishList(1);
                    // live rows (clones of the layout's three row kinds, by price)
                    wishPop.L.Show("next_place", false);
                    break;
                case "buy_wish":
                    Progress.DesignScene(12, 820, new[] { "1:lights", "1:sign" });
                    ShowHome(false);
                    OpenBuyCard(1, 1, false);
                    break;
                case "settings": ShowHome(false); OpenSettings(); Authored(settingsPop.L, doc); break;
                case "daily": ShowHome(false); OpenDailyPopup(); Authored(dailyPop.L, doc); break;
                case "freeplay": ShowHome(false); OpenFreePlayPopup(); freePop.L.Show("resume", true); Authored(freePop.L, doc); break;
                case "map": ShowHome(false); ShowMap(); break;
                case "level_start": ShowHome(false); ShowMap(); yield return null; OpenStartPopup(13); Authored(startPop.L, doc); break;
            }
            string sel = WebBridge.Param("select");
            if (play && !string.IsNullOrEmpty(sel))
            {
                // ?select=r,c;r,c (debug): hold a selection on those cells
                board.DemoBegin();
                foreach (var rc in sel.Split(';')) { var q = rc.Split(','); board.AddCell(int.Parse(q[0]) * State.Topo.Width + int.Parse(q[1])); }
            }
            if (play) { Authored(gameL, doc); var ub = gameL.Btn("undo"); if (ub != null) ub.Interactable = true; }
            // home screens show live content (the wish tag sits on the next wish's own spot)
            if (name == "map" || name == "level_start") Authored(mapL, doc);
            if (name == "home" || name == "home_all" || name == "home_afford" || name == "settings" || name == "daily" || name == "freeplay" || name == "wishlist" || name == "buy_wish") HomeSceneTweaks(doc);
            yield return new WaitForSecondsRealtime(0.6f);
            // hold every animation at rest
            foreach (var p in popups) if (p.Open) { Tween.Kill(p); p.Group.alpha = 1f; if (p.CardGroup != null) p.CardGroup.alpha = 1f; if (p.Scrim != null && p.Scrim.Img != null) p.Scrim.Img.color = Pal.A(p.Scrim.Img.color, p.ScrimAlpha); }
            sceneReady = true;
            Publish();
        }

        bool sceneReady;

        /// <summary>A level from the layout's board: tokens 1 5 10 25 (coins), I&lt;v&gt; (IOU slip under a coin), B (box over a
        /// coin), G (gap); goals from the HUD goal icons and counts; moves from the moves numeral.</summary>
        void StartDesignLevel(string name, Dictionary<string, Dictionary<string, object>> doc)
        {
            var rows = (List<object>)doc["board"]["cells"];
            int h = rows.Count, w = ((string)rows[0]).Split(' ').Length;
            var cells = new int[w * h];
            ulong holes = 0, crates = 0, tiles = 0;
            for (int r = 0; r < h; r++)
            {
                var toks = ((string)rows[r]).Split(' ');
                for (int c = 0; c < w; c++)
                {
                    string t = toks[c];
                    int i = r * w + c;
                    if (t == "G") { holes |= 1UL << i; cells[i] = 0; continue; }
                    if (t == "B" || t == "BT") { crates |= 1UL << i; cells[i] = 5; continue; }
                    if (t.StartsWith("I")) { tiles |= 1UL << i; t = t.Length > 1 && t != "IP" ? t.Substring(1) : "1"; }
                    cells[i] = int.Parse(t, CultureInfo.InvariantCulture);
                }
            }
            var goals = new List<LevelGoal>();
            for (int g = 1; g <= 2; g++)
            {
                Dictionary<string, object> ic, ct, grp;
                if (!doc.TryGetValue("g" + g + "_icon", out ic) || !doc.TryGetValue("g" + g + "_count", out ct)) continue;
                if (doc.TryGetValue("g" + g, out grp) && grp.ContainsKey("hidden") && (bool)grp["hidden"]) continue;
                string spr = (string)ic["sprite"];
                int n = int.Parse((string)ct["text"], CultureInfo.InvariantCulture);
                if (spr.StartsWith("coin_")) goals.Add(LevelGoal.Make(int.Parse(spr.Substring(5), CultureInfo.InvariantCulture), Math.Max(1, n)));
                else if (spr == "obj_iou") goals.Add(LevelGoal.Tiles());
                else if (spr == "obj_box") goals.Add(LevelGoal.Crates());
                else goals.Add(LevelGoal.Bank(Math.Max(1, n) * 100));
            }
            int moves = 18;
            Dictionary<string, object> mn;
            if (doc.TryGetValue("moves_num", out mn)) int.TryParse((string)mn["text"], out moves);
            if (moves <= 0) moves = 18;
            var def = new LevelDefinition
            {
                Id = name == "tutorial" ? 1 : 12, Room = 1, Number = 12, Width = w, Height = h, Weights = new[] { 35, 30, 25, 10 }, Seed = 12, MaxChain = 6,
                Bar = BarRule.AnySum, Payout = StreakPayout.Linear, Goals = goals.ToArray(), MoveLimit = moves, Star2 = 1, Star3 = 2,
            };
            def.SetBoard(w, h, cells, holes, crates, tiles);
            dailyRun = false;
            practice = false;
            BeginLevel(def.Id, def, true);
            displayBank = 300;
            changeCents = 65; changeShown = 65;
            RefreshHud(false);
        }

        static int[] Cells(Dictionary<string, object> boardEl, string key)
        {
            var l = boardEl.ContainsKey(key) ? (List<object>)boardEl[key] : new List<object>();
            int w = ((string)((List<object>)boardEl["cells"])[0]).Split(' ').Length;
            var r = new int[l.Count];
            for (int i = 0; i < l.Count; i++) { var rc = (List<object>)l[i]; r[i] = Convert.ToInt32(rc[0]) * w + Convert.ToInt32(rc[1]); }
            return r;
        }

        void SelectCells(Dictionary<string, Dictionary<string, object>> doc, bool valid)
        {
            board.DemoBegin();
            foreach (int c in Cells(doc["board"], "select")) board.AddCell(c);
        }

        /// <summary>Apply a screen doc's authored content to a live layout: geometry keys as patches (so e.g. the one-goal
        /// row narrows), then texts, button labels, bar values, toggles, sprites (wish ids mapped to shipped art) and hidden.</summary>
        void Authored(Layout L, Dictionary<string, Dictionary<string, object>> doc)
        {
            // geometry is the game's own (screens2 plus the owner's review changes); only content comes from the layout file
            L.Relayout();
            foreach (var kv in doc)
            {
                var n = L[kv.Key];
                if (n == null || n.Rt == null) continue;
                var e = kv.Value;
                if (e.ContainsKey("hidden")) n.Rt.gameObject.SetActive(!(bool)e["hidden"]);
                if (e.ContainsKey("text") && (n.Text != null || n.Label != null)) L.Text(kv.Key, (string)e["text"]);
                if (e.ContainsKey("label") && n.Label != null) L.Text(kv.Key, (string)e["label"]);
                if (e.ContainsKey(ctx.Profile) && e[ctx.Profile] is Dictionary<string, object> pe && pe.ContainsKey("label") && n.Label != null) L.Text(kv.Key, (string)pe["label"]);
                if (e.ContainsKey("value") && n.Fill != null) L.SetValue(kv.Key, Convert.ToSingle(e["value"], CultureInfo.InvariantCulture));
                if (e.ContainsKey("on") && n.Toggle != null) n.Toggle.SetVisual((bool)e["on"], false);
                if (e.ContainsKey("sprite") && n.Img != null && n.Type == "image" && Array.IndexOf(KeepSprite, kv.Key) < 0)
                {
                    string sp = (string)e["sprite"], alias;
                    if (SpriteAlias.TryGetValue(sp, out alias)) sp = alias;
                    if (Theme.Has(sp) && n.SpriteId != sp) L.SetSprite(kv.Key, sp);
                }
            }
        }

        /// <summary>The home scenes: the wish tag and launcher as the design shows them (record player tag; Free Play shown
        /// locked at "Level 20" to demonstrate the locked state; Daily Deal badge).</summary>
        void HomeSceneTweaks(Dictionary<string, Dictionary<string, object>> doc)
        {
            var free = launches["Free Play"];
            var ic = homeL[free.Icon];
            bool locked = !(doc.ContainsKey("nav_free_label") && (string)doc["nav_free_label"]["text"] == "Free Play");
            if (locked) { ic.Img.material = UiShaders.Desat(0.7f); ic.Img.color = new Color(1, 1, 1, 0.6f); free.Lock.enabled = true; homeL.Text(free.Label, "Free Play"); homeL[free.Label].Text.color = Pal.Muted; }
            foreach (var l in launches.Values) l.Badge.gameObject.SetActive(l.Name == "Daily Deal");
            launches["Daily Deal"].BadgeText.text = "1";
            homeL.Text("level_btn", "Level 13");
        }
    }
}
