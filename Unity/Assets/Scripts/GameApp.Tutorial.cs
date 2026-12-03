using System;
using System.Collections.Generic;
using System.Text;
using CoinChain.Core;
using TMPro;
using UnityEngine;

namespace CoinChain.Game
{
    /// <summary>
    /// Tutorial for drag-to-sum (uiux-audit D.3; screens2 "tutorial"): on forced steps the screen dims 55% with a rounded
    /// cut-out around the lit coins, a ghost hand drags across them with the selection and sum tag in sync, and a coach
    /// bubble on the board holds one line; only the lit path accepts a drag. Free-input steps (new blockers at L16 / L31 /
    /// L46, lines at L49 / L53) show the line on paper in the lane above the board and a ring on the new piece. Steps: L1
    /// (5¢), L2 bend, L3 "lands where you stop" (+ the Undo tip), L4 $1 into the jar, L5 make a coin then the shiny-coin
    /// streak. Reactive hints (max 3 each, never on forced steps) and the idle finger (8 s, levels 1-15). Shown on a level's
    /// first play only (and in How to play's practice run).
    /// </summary>
    public sealed partial class GameApp
    {
        sealed class Step { public int[] Path; public bool Restrict, HotPath, LastRing; public string Line; public int[] Rings; }

        readonly List<Step> steps = new List<Step>();
        int stepIndex = -1;
        float stepAt = -1f, idleSince;
        bool idleShown, practice, coachLineOn;
        int tapNoDrag, idleHints, reactiveShown;
        string lastHint = "", coachLine = "";
        public int CoachSteps;
        Layout coachL;
        RectTransform coachLayer;

        bool ForcedStep => stepIndex >= 0 && stepIndex < steps.Count && steps[stepIndex].Restrict && stepAt < 0f;

        void BuildTutorialOverlay()
        {
            coachLayer = Ui.Stretch(Ui.Rect("CoachLayer", overlayLayer));
            board.Build(this, gameL["board"].Rt, fxLayer, coachLayer);
            coachL = NewLayout("tutorial", overlayLayer, false);
            coachL.Root.name = "CoachBubbleLayer";
            coachL.Show("coach_dim", false);           // the board draws the dim with its stencil cut-out
            coachL.Show("hand", false);                // and the ghost hand
            coachL.Show("sum", false);                 // and the sum tag (BoardView)
            coachL["coach"].Rt.name = "CoachNote";
            coachL["coach_text"].Rt.name = "CoachLine";
            coachL.Root.gameObject.SetActive(false);
            // free-input coach line: a paper strip in the toast lane (stays while the step lasts)
            coachLineL = NewLayout("toast", overlayLayer, false);
            coachLineL.Root.name = "CoachLineLayer";
            coachLineL.Show("shiny", false);
            coachLineL["toast"].Rt.name = "CoachStrip";
            coachLineL.Root.gameObject.SetActive(false);
        }

        Layout coachLineL;

        void BeginTutorial(float delay)
        {
            EndTutorial();
            if (dailyRun || levelDef == null) return;
            bool first = practice || !Progress.Beaten(levelId);
            var sol = levelDef.Calibration != null ? levelDef.Calibration.Solution : null;
            int[] p0 = sol != null && sol.Length > 0 ? sol[0] : null;
            string line = levelDef.Hint ?? "";
            if (first)
            {
                switch (levelId)
                {
                    case 1: case 2: case 4:
                        steps.Add(new Step { Path = p0, Restrict = true, Line = line });
                        break;
                    case 3:
                        steps.Add(new Step { Path = p0, Restrict = true, Line = line, LastRing = true });
                        break;
                    case 5:
                        steps.Add(new Step { Path = p0, Restrict = true, Line = "Make a coin first." });
                        steps.Add(new Step { HotPath = true, Restrict = true, Line = line });
                        break;
                    case 16:
                        steps.Add(new Step { Path = p0, Line = line, Rings = FirstCells(i => State.Topo.IsHole(i), 1) });
                        break;
                    case 31:
                        steps.Add(new Step { Path = p0, Line = line, Rings = FirstCells(i => State.IsTile(i), 1) });
                        break;
                    case 46:
                        steps.Add(new Step { Path = p0, Line = line, Rings = FirstCells(i => State.IsCrate(i), 1) });
                        break;
                    default:
                        if (levelDef.Intro && line.Length > 0) steps.Add(new Step { Line = line });
                        break;
                }
            }
            stepIndex = steps.Count > 0 ? 0 : -1;
            stepAt = steps.Count > 0 ? Time.realtimeSinceStartup + delay : -1f;
            idleSince = Time.realtimeSinceStartup;
            idleShown = false;
            if (levelId == 3 && first && !Progress.CoachDone(Coach.UndoTip))
            {
                Progress.SetCoach(Coach.UndoTip);
                undoTipAt = Time.realtimeSinceStartup + delay - 0.1f;
            }
        }

        float undoTipAt = -1f;

        int[] FirstCells(Func<int, bool> pred, int max)
        {
            var l = new List<int>();
            for (int i = 0; i < State.Cells.Length && l.Count < max; i++) if (pred(i)) l.Add(i);
            return l.ToArray();
        }

        void EndTutorial()
        {
            steps.Clear();
            stepIndex = -1;
            stepAt = -1f;
            undoTipAt = -1f;
            if (board != null) board.HideGuide();
            HideCoachLine();
        }

        void HideCoachLine()
        {
            coachLine = "";
            coachLineOn = false;
            if (coachL != null) coachL.Root.gameObject.SetActive(false);
            if (coachLineL != null) coachLineL.Root.gameObject.SetActive(false);
        }

        /// <summary>Forced steps: the coach bubble on the board (tail flipped, -1 deg, paper shadow); other steps: a paper
        /// strip in the lane above the board.</summary>
        void ShowCoachLine(string line, bool forced)
        {
            HideCoachLine();
            if (string.IsNullOrEmpty(line)) return;
            coachLine = line;
            if (forced)
            {
                coachL.Text("coach_text", TwoLines(line, coachL["coach_text"].R.width, "body_l"));
                PlaceCoachBubble();
                coachL.Root.gameObject.SetActive(true);
                coachL.Root.SetAsLastSibling();
                var rt = coachL.Rt("coach");
                if (!Motion.Reduce) Tween.Run(0.24f, k => rt.localScale = Vector3.one * Mathf.Lerp(0.9f, 1f, Ui.EaseOutBack(k, 1.4f)), () => rt.localScale = Vector3.one, rt);
            }
            else
            {
                coachLineOn = true;
                var st = Theme.Type("body_l", ctx.Compact);
                float maxW = ctx.Compact ? 328f : 342f;
                coachLineL.Patch("toast", "w", (double)Mathf.Clamp(TextKit.Width(line, st) + 48f, 160f, maxW));
                coachLineL.Relayout();
                coachLineL.Root.gameObject.SetActive(true);
                coachLineL.Text("toast_text", line);
            }
        }

        /// <summary>Round 6: the coach bubble leaves the board. Preferred: centred 16 pt under the board frame, pointer up (the
        /// bottom bar is hidden in the first levels). When the jar or Undo is showing and the bubble would not fit above
        /// them: between the top bar and the board, pointer down, if it fits there without covering coins; otherwise under
        /// the board, kept just above the bottom bar.</summary>
        void PlaceCoachBubble()
        {
            // the board's drawn rect (the layout slot can be taller than the fitted board)
            var b = board.BoardRect;
            float h = ctx.Compact ? 104f : 112f;
            float limit = ctx.H;
            foreach (var id in new[] { "undo", "jar", "meter" })
            {
                var n = gameL[id];
                if (n != null && n.Rt != null && n.Rt.gameObject.activeInHierarchy) limit = Mathf.Min(limit, n.R.y - 8f);
            }
            limit = Mathf.Min(limit, ctx.Safe.yMax - 6f);
            float hudBottom = gameL["goal_note"].R.yMax;
            // under the board: 16 pt gap and the full bubble when there is room; on a short screen the gap narrows to 10 pt
            // and the bubble to 86 pt (two lines still fit) before another place is tried
            float gapB = 16f, hb = h;
            if (b.yMax + gapB + hb > limit) { gapB = 10f; hb = Mathf.Max(86f, limit - b.yMax - gapB); }
            bool below = b.yMax + gapB + hb <= limit;
            bool above = !below && b.y - 12f - h >= hudBottom + 8f;
            if (below && hb < h)
            {
                coachL.Patch("coach", "h", (double)hb);
                coachL.Patch("coach", "compact", new Dictionary<string, object> { { "w", 280.0 }, { "h", (double)hb }, { "y", (double)gapB } });
            }
            else coachL.Patch("coach", "h", null);
            coachL.Patch("coach", "w", (double)Mathf.Min(300f, ctx.Compact ? 280f : 296f));
            if (above)
            {
                float ya = -12f;
                coachL.Patch("coach", "anchor", "tc"); coachL.Patch("coach", "pivot", "bc"); coachL.Patch("coach", "y", (double)ya);
                coachL.Patch("coach", "compact", new Dictionary<string, object> { { "w", 280.0 }, { "h", 104.0 }, { "y", (double)ya } });
                coachL.Patch("coach_text", "y", null);
            }
            else
            {
                float y = below ? gapB : Mathf.Max(4f, limit - h - b.yMax);
                float hh = below ? hb : h;
                coachL.Patch("coach", "anchor", "bc"); coachL.Patch("coach", "pivot", "tc"); coachL.Patch("coach", "y", (double)y);
                coachL.Patch("coach", "compact", new Dictionary<string, object> { { "w", 280.0 }, { "h", (double)hh }, { "y", (double)y } });
                // the bubble is turned over (pointer up): its body is the lower part (the pointer is about 18% of the height),
                // the text is centred in it
                float ty = Mathf.Round(hh * 0.18f + (hh * 0.82f - 52f) / 2f);
                coachL.Patch("coach_text", "y", (double)ty);
                coachL.Patch("coach_text", "compact", new Dictionary<string, object> { { "y", (double)ty } });
            }
            coachL.Patch("coach", "rotate", 0.0);
            coachL.Patch("coach", "flipy", !above);        // pointer up toward the board when the bubble is under it
            coachL.Relayout();
        }

        void StartStep()
        {
            if (stepIndex < 0 || stepIndex >= steps.Count) return;
            var st = steps[stepIndex];
            CoachSteps++;
            int[] path = st.Path;
            if (st.HotPath) path = HotBillPath();
            bool hasPath = path != null && path.Length >= 2 && ValidNow(path);
            if (!hasPath && (st.Path != null || st.HotPath))
            {
                stepIndex++;
                if (stepIndex >= steps.Count) stepIndex = -1; else stepAt = Time.realtimeSinceStartup;
                return;
            }
            board.ShowGuide(st.LastRing && path != null ? new[] { path[path.Length - 1] } : st.Rings);
            if (hasPath) board.ShowCoach(path, st.Restrict, true);
            ShowCoachLine(st.Line, st.Restrict && hasPath);
            if (coachL.Root.gameObject.activeSelf) coachL.Root.SetAsLastSibling();
        }

        bool ValidNow(int[] path)
        {
            int sum;
            string why;
            return Rules.ValidatePath(State, path, out sum, out why);
        }

        /// <summary>L5 second step: a path through the shiny coin that makes $1 (prefers the stored line when it does).</summary>
        int[] HotBillPath()
        {
            var sol = levelDef.Calibration != null ? levelDef.Calibration.Solution : null;
            if (sol != null && levelPaths.Count < sol.Length && ValidNow(sol[levelPaths.Count]) && Array.IndexOf(sol[levelPaths.Count], State.HotCell) >= 0) return sol[levelPaths.Count];
            if (State.HotCell < 0) return null;
            int[] best = null;
            var path = new List<int> { State.HotCell };
            HotDfs(path, State.Cells[State.HotCell], ref best);
            return best;
        }

        void HotDfs(List<int> path, int sum, ref int[] best)
        {
            if (best != null || sum > GameConfig.Dollar) return;
            if (path.Count >= 2 && sum == GameConfig.Dollar)
            {
                var arr = path.ToArray();
                if (ValidNow(arr)) { best = arr; return; }
            }
            if (path.Count >= Cfg.EffectiveMaxChain) return;
            int last = path[path.Count - 1];
            for (int k = State.Topo.NbrStart[last]; k < State.Topo.NbrStart[last + 1]; k++)
            {
                int n = State.Topo.Nbr[k];
                if (path.Contains(n) || State.Cells[n] <= 0 || State.IsCrate(n)) continue;
                path.Add(n);
                HotDfs(path, sum + State.Cells[n], ref best);
                path.RemoveAt(path.Count - 1);
            }
        }

        void OnTutorialMove(int[] path, MoveResult res)
        {
            idleShown = false;
            idleSince = Time.realtimeSinceStartup;
            tapNoDrag = 0;
            board.HideGuide();
            if (stepIndex < 0 || stepIndex >= steps.Count) return;
            HideCoachLine();
            stepIndex++;
            if (stepIndex >= steps.Count) { stepIndex = -1; return; }
            stepAt = float.MaxValue;
        }

        void OnBoardSettledTutorial()
        {
            idleSince = Time.realtimeSinceStartup;
            idleShown = false;
            if (stepIndex >= 0 && stepIndex < steps.Count && stepAt == float.MaxValue) stepAt = Time.realtimeSinceStartup + 0.15f;
            if (State != null && State.HotCell >= 0 && RunIsCompound && stepIndex < 0 && !Progress.CoachDone(Coach.ShinyToast) && (mode != Mode.Level || dailyRun || levelId >= 5))
            {
                Progress.SetCoach(Coach.ShinyToast);
                Toast("Shiny coin! Use it again for a streak.", 2.4f);
            }
        }

        void UpdateTutorial()
        {
            if (!inGame || board == null) return;
            float now = Time.realtimeSinceStartup;
            if (undoTipAt > 0f && now >= undoTipAt && !GoalCardOn)
            {
                undoTipAt = -1f;
                Toast("Made a mistake? Undo once per try.", 2.5f);
                if (!Motion.Reduce) { var u = gameL.Rt("undo"); Tween.Run(0.6f, k => u.localScale = Vector3.one * (1f + 0.12f * Mathf.Sin(k * Mathf.PI * 2f)), () => u.localScale = Vector3.one, u); }
            }
            if (stepAt > 0f && stepAt != float.MaxValue && now >= stepAt && !GoalCardOn && !board.Busy && !runOver)
            {
                stepAt = -1f;
                StartStep();
            }
            bool coaching = stepIndex >= 0;
            if (!coaching && !idleShown && mode == Mode.Level && !dailyRun && levelId <= 15 && CanPlay && !board.Busy && !board.CoachActive)
            {
                float wait = levelId == 1 ? 4f : 8f;
                if (now - idleSince >= wait)
                {
                    idleShown = true;
                    idleHints++;
                    var p = board.FindDemoPath(Mathf.Min(6, Cfg.EffectiveMaxChain), false);
                    if (p != null) board.ShowCoach(p, false, false);
                }
            }
        }

        /// <summary>Reactive hints (D.3), at most 3 times each and never on a forced step.</summary>
        public void OnReactive(int hint, int value)
        {
            if (ForcedStep || board.Restrict) return;
            if (hint == Hint.TapNoDrag) { if (++tapNoDrag < 2) return; tapNoDrag = 0; }
            if (Progress.HintCount(hint) >= Hint.Max) return;
            string line = hint == Hint.TapNoDrag ? "Keep your finger down and drag."
                        : hint == Hint.InvalidSum ? value + "¢ isn't a coin. Make 5¢, 10¢, 25¢ or $1."
                        : hint == Hint.OverCap ? "Six coins at most."
                        : "Coins must touch side by side.";
            if (hint == Hint.OverCap && value != 6) line = value > 0 ? value + " coins at most." : line;
            Progress.CountHint(hint);
            reactiveShown++;
            lastHint = line;
            Toast(line, 2.2f);
        }

        /// <summary>Settings > How to play: replay level 1's coached steps as practice (pays nothing, records nothing).</summary>
        void StartPractice()
        {
            practice = true;
            dailyRun = false;
            BeginLevel(1, Campaign.Level(1), false);
        }

        void AppendTutorialState(StringBuilder sb)
        {
            sb.Append(",\"tutorial\":{\"step\":").Append(stepIndex).Append(",\"steps\":").Append(steps.Count)
              .Append(",\"line\":\"").Append(Esc(coachLine)).Append('"')
              .Append(",\"started\":").Append(CoachSteps).Append(",\"idleHints\":").Append(idleHints).Append(",\"reactive\":").Append(reactiveShown)
              .Append(",\"lastHint\":\"").Append(Esc(lastHint)).Append("\",\"practice\":").Append(practice ? "true" : "false")
              .Append(",\"homeCoach\":").Append(homeCoachOn ? "true" : "false").Append(",\"purchases\":").Append(Purchases).Append('}');
        }
    }
}
