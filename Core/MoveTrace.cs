using System;
using System.Collections.Generic;

namespace CoinChain.Core
{
    public enum MoveEventKind
    {
        /// <summary>Value = streak after the move, From = 1 if the path used the hot coin, else 0. Always the first event.</summary>
        Streak = 0,
        /// <summary>From = cell emptied, Value = coin value it held. One per path cell, in cell-index order.</summary>
        Remove = 1,
        /// <summary>To = cell that receives the merged coin (before gravity), Value = coin value.</summary>
        Place = 2,
        /// <summary>Value = cents banked, Streak = streak it was banked at. From = -1 for a bar, or the placed cell for a vault bonus.</summary>
        Bank = 3,
        /// <summary>A coin fell: From -> To (same column), Value = coin value. Column by column, bottom-most coin first.</summary>
        Fall = 4,
        /// <summary>A new coin appeared at To with Value (refill order: column by column left to right, lowest empty cell first).</summary>
        Spawn = 5,
        /// <summary>The board had no move after refill and was revived. Value = Rules.OrdinaryDead (reshuffle) or
        /// Rules.CompositionDead (redraw). The final layout is in <see cref="MoveTrace.BoardAfter"/>.</summary>
        DeadBoard = 6,
        /// <summary>Level rules: a merge placed its coin on a deposit tile and cleared it. From = To = the tile cell,
        /// Value = the coin placed. Emitted right after the Place event.</summary>
        TileClear = 7,
        /// <summary>Level rules: a crate opened because the path touched an orthogonal neighbour. From = To = the crate cell,
        /// Value = the coin inside (now free; it may fall in the Fall events that follow). After Place/Bank/TileClear, before
        /// any Fall; cell-index order.</summary>
        CrateOpen = 8,
        /// <summary>Level rules (added by <see cref="LevelGame"/>, never by Rules.Apply): goal From (index into the level's
        /// goals) became complete on this move; Value = its progress. Last events of the move.</summary>
        GoalComplete = 9
    }

    public struct MoveEvent
    {
        public MoveEventKind Kind;
        public int From;
        public int To;
        public int Value;
        public int Streak;

        public MoveEvent(MoveEventKind kind, int from, int to, int value, int streak)
        {
            Kind = kind;
            From = from;
            To = to;
            Value = value;
            Streak = streak;
        }

        public override string ToString()
        {
            return Kind + " from " + From + " to " + To + " value " + Value + " streak " + Streak;
        }
    }

    /// <summary>
    /// Optional recorder for <see cref="Rules.Apply"/>: the ordered list of what happened (for animation / logging), plus the
    /// board and hot cell after the move. Recording never changes the outcome or the RNG stream. Reuse one instance; Apply
    /// clears it.
    /// </summary>
    public sealed class MoveTrace
    {
        public readonly List<MoveEvent> Events = new List<MoveEvent>(64);
        public MoveResult Result;
        /// <summary>Cells after the whole move (including any dead-board revive).</summary>
        public int[] BoardAfter = new int[0];
        public int HotAfter = -1;

        public void Clear()
        {
            Events.Clear();
            Result = default(MoveResult);
            HotAfter = -1;
        }

        internal void Add(MoveEventKind kind, int from, int to, int value, int streak)
        {
            Events.Add(new MoveEvent(kind, from, to, value, streak));
        }

        internal void Finish(GameState s, MoveResult res)
        {
            Result = res;
            if (BoardAfter.Length != s.Cells.Length) BoardAfter = new int[s.Cells.Length];
            Array.Copy(s.Cells, BoardAfter, s.Cells.Length);
            HotAfter = s.HotCell;
        }

        public int CountOf(MoveEventKind kind)
        {
            int n = 0;
            for (int i = 0; i < Events.Count; i++) if (Events[i].Kind == kind) n++;
            return n;
        }
    }
}
