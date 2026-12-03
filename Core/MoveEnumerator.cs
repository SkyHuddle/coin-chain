using System;

namespace CoinChain.Core
{
    /// <summary>
    /// A move reduced to what determines its outcome: the set of cells (bitmask) and the cell that receives the merged coin.
    /// For 100-sum moves nothing is placed, so <see cref="Place"/> is -1 and moves with the same cell set are one move.
    /// </summary>
    public struct Move
    {
        public ulong Mask;
        public int Place;
        public int Sum;
        public int Len;

        public Move(ulong mask, int place, int sum, int len)
        {
            Mask = mask;
            Place = place;
            Sum = sum;
            Len = len;
        }

        public bool Contains(int cell) { return ((Mask >> cell) & 1UL) != 0; }

        public override string ToString()
        {
            return "sum " + Sum + " len " + Len + " place " + Place + " mask 0x" + Mask.ToString("X");
        }
    }

    /// <summary>
    /// Enumerates every distinct valid move (dedupe on cell set + placement) with a DFS over simple paths.
    /// Exact pruning: running sum &gt; 100, path length, "no target still reachable with the remaining length", the bar rule
    /// (under <see cref="BarRule.FourQuarters"/> a path that holds any non-25 coin can never become a valid 100, so its running
    /// sum is capped at the largest smaller target), and optionally a memo of visited (cell set, path end) states - the
    /// continuation of a path depends only on that pair, so revisiting it can never produce a new outcome. An optional node
    /// budget makes very large move spaces (8-neighbour boards) tractable; when the budget is hit <see cref="CapHit"/> is set
    /// and the result is a deterministic subset (same board => same subset).
    ///
    /// Unlimited chains (<see cref="GameConfig.UnlimitedChains"/>): <see cref="AnyMove"/> and <see cref="AnyDollar"/> stay
    /// exact (paths of up to <see cref="ExactLen"/> coins first, then an exhaustive memoised search over every length, under
    /// <see cref="LongSearchBudget"/>). <see cref="Enumerate"/> is exact for paths of up to <see cref="ExactLen"/> coins and,
    /// for longer paths, records every valid target hit along <see cref="WalksPerCell"/> uniformly random self-avoiding walks
    /// from every start cell. Walk choices are seeded from a hash of the board, so the same board always yields the same list,
    /// whichever bot asks. Set <see cref="SampleLongPaths"/> = false for an exhaustive (budgeted) list.
    /// Not thread-safe: use one instance per thread.
    /// </summary>
    public sealed class MoveEnumerator
    {
        readonly Topology topo;
        readonly GameConfig cfg;
        readonly bool placeFirst;
        readonly bool quarterBars;
        readonly int maxLen;
        readonly int minLen;
        readonly int stride;
        readonly bool[] isTargetAll = new bool[101];
        readonly bool[] isTarget100 = new bool[101];
        readonly bool[] reachAll;
        readonly bool[] reachNo100;
        readonly bool[] reach100;
        readonly LongSet memo = new LongSet(1 << 16);
        readonly LongSet results = new LongSet(1 << 12);
        readonly int[] cand = new int[8];

        // per-call state
        int[] vals;
        bool[] isTarget;
        bool[] reachQ;   // used while every coin on the path is a 25
        bool[] reachMix; // used once the path holds any other coin (null = prune)
        int curMax;
        ulong blocked;   // crated cells: never part of a path
        bool memoOn;
        int start;
        long nodes;
        long limit;
        bool stopOnFirst;
        bool found;

        public Move[] Moves = new Move[1024];
        public int Count;
        public bool CapHit;
        public long LastNodes;

        /// <summary>Unlimited chains only: paths of up to this many coins are enumerated exactly.</summary>
        public int ExactLen = 10;
        /// <summary>Unlimited chains only: random self-avoiding walks per start cell for paths longer than <see cref="ExactLen"/>.</summary>
        public int WalksPerCell = 24;
        /// <summary>Unlimited chains only: true = exact-short + sampled-long, false = exhaustive memoised (budgeted) enumeration.
        /// Default: sample under AnySum (the exhaustive list there is ~30-40k moves and often exceeds 5M nodes), exhaustive under
        /// FourQuarters (mixed paths are capped at 25c, so the memoised search is cheap: ~0.4 ms mid, ~22 ms penny-heavy).</summary>
        public bool SampleLongPaths = true;
        /// <summary>Moves in the last <see cref="Enumerate"/> that came from the long-path sampler (longer than ExactLen).</summary>
        public int SampledCount;
        /// <summary>The last Enumerate found nothing by exact-short + sampling and fell back to the exhaustive search.</summary>
        public bool FallbackUsed;
        public long FallbackCount;

        public const long Unlimited = long.MaxValue / 4;
        /// <summary>Node cap for the exhaustive long-path phase of existence checks and of the empty-list fallback (unlimited chains).</summary>
        public long LongSearchBudget = 4_000_000;

        static readonly int[] RotTable = BuildRotTable();

        static int[] BuildRotTable()
        {
            var t = new int[9 << 6];
            for (int d = 1; d <= 8; d++)
                for (int h = 0; h < 64; h++) t[(d << 6) | h] = h % d;
            return t;
        }

        /// <summary>
        /// Memoise (cell set, end) states. Always correct. Default: on for 8-neighbour (cuts the search by orders of
        /// magnitude), off for 4-neighbour (only ~15% fewer nodes there, and the table costs cache). Exhaustive searches over
        /// unlimited chains always memoise.
        /// </summary>
        public bool UseMemo;

        public MoveEnumerator(GameConfig config, Topology topology)
        {
            cfg = config;
            topo = topology;
            placeFirst = config.PlaceOnFirst;
            quarterBars = config.Bar == BarRule.FourQuarters;
            maxLen = Math.Min(config.EffectiveMaxChain, topology.Count);
            minLen = config.MinPath;
            stride = maxLen + 1;
            foreach (int t in config.Targets()) isTargetAll[t] = true;
            isTarget100[GameConfig.Dollar] = true;
            var no100 = (bool[])isTargetAll.Clone();
            no100[GameConfig.Dollar] = false;
            reachAll = BuildReach(isTargetAll, config.MaxCoinValue);
            reachNo100 = BuildReach(no100, config.MaxCoinValue);
            reach100 = BuildReach(isTarget100, config.MaxCoinValue);
            UseMemo = topology.Diagonal;
            SampleLongPaths = config.Bar == BarRule.AnySum;
        }

        public Topology Topology => topo;
        public GameConfig Config => cfg;
        bool TwoPhase => cfg.UnlimitedChains && ExactLen < maxLen;
        bool Sampling => TwoPhase && SampleLongPaths;

        bool[] BuildReach(bool[] targets, int maxCoin)
        {
            // reach[s * (maxLen+1) + r]: from running sum s, with at most r more coins, is some target hit (or s itself a target)?
            var t = new bool[101 * (maxLen + 1)];
            for (int s = 0; s <= 100; s++)
            {
                for (int r = 0; r <= maxLen; r++)
                {
                    bool ok = targets[s];
                    for (int T = s + 1; T <= 100 && !ok; T++)
                        if (targets[T] && T - s <= r * maxCoin) ok = true;
                    t[s * (maxLen + 1) + r] = ok;
                }
            }
            return t;
        }

        /// <summary>Enumerate the distinct valid moves into <see cref="Moves"/>[0..Count) (see the class notes for unlimited chains).</summary>
        public int Enumerate(GameState s, long nodeBudget = Unlimited)
        {
            SampledCount = 0;
            FallbackUsed = false;
            var rm = quarterBars ? reachNo100 : reachAll;
            if (!Sampling)
            {
                Run(s, isTargetAll, reachAll, rm, false, nodeBudget, maxLen, UseMemo || cfg.UnlimitedChains);
                return Count;
            }
            Run(s, isTargetAll, reachAll, rm, false, nodeBudget, ExactLen, UseMemo);
            bool cap = CapHit;
            long n0 = nodes;
            int shortCount = Count;
            Walks(s, reachAll, rm);
            SampledCount = Count - shortCount;
            if (Count == 0)
            {
                // No short move and the walks missed: exhaustive memoised search keeps the list non-empty whenever a move exists.
                FallbackUsed = true;
                FallbackCount++;
                Run(s, isTargetAll, reachAll, rm, false, LongSearchBudget, maxLen, true);
                cap |= CapHit;
                n0 += nodes;
            }
            CapHit = cap;
            LastNodes = n0;
            return Count;
        }

        /// <summary>Is there any valid move? (Early exit, exact unless the budget is hit.)</summary>
        public bool AnyMove(GameState s, long nodeBudget = Unlimited)
        {
            var rm = quarterBars ? reachNo100 : reachAll;
            return Exists(s, isTargetAll, reachAll, rm, nodeBudget);
        }

        /// <summary>Is there a valid bar (a chain summing to exactly 100 that the bar rule accepts)?</summary>
        public bool AnyDollar(GameState s, long nodeBudget = Unlimited)
        {
            var rm = quarterBars ? null : reach100;
            return Exists(s, isTarget100, reach100, rm, nodeBudget);
        }

        bool Exists(GameState s, bool[] targets, bool[] rq, bool[] rm, long nodeBudget)
        {
            if (!TwoPhase)
            {
                Run(s, targets, rq, rm, true, nodeBudget, maxLen, UseMemo);
                return found;
            }
            Run(s, targets, rq, rm, true, nodeBudget, ExactLen, UseMemo);
            if (found) return true;
            bool cap = CapHit;
            Run(s, targets, rq, rm, true, Math.Min(nodeBudget, LongSearchBudget), maxLen, true);
            CapHit |= cap;
            return found;
        }

        ulong BoardHash()
        {
            ulong h = 0x12345UL;
            for (int i = 0; i < vals.Length; i++) h = Rng.Mix(h ^ (ulong)(uint)vals[i] ^ ((ulong)i << 40));
            return h;
        }

        void Run(GameState s, bool[] targets, bool[] rq, bool[] rmix, bool firstOnly, long budget, int lenLimit, bool useMemo)
        {
            if (s.Topo.Count != topo.Count || s.Config.Diagonal != cfg.Diagonal || s.Topo.HoleMask != topo.HoleMask)
                throw new ArgumentException("Enumerator/state topology mismatch");
            vals = s.Cells;
            blocked = s.CrateMask;
            isTarget = targets;
            reachQ = rq;
            reachMix = rmix;
            curMax = Math.Min(lenLimit, maxLen);
            memoOn = useMemo;
            stopOnFirst = firstOnly;
            found = false;
            CapHit = false;
            nodes = 0;
            Count = 0;
            memo.Clear();
            results.Clear();

            int n = topo.Count;
            // Deterministic per-board rotation of the start order so a capped search is not always biased to the top-left.
            ulong h = BoardHash();
            int rot = (int)(h % (ulong)n);

            for (int k = 0; k < n; k++)
            {
                start = (k + rot) % n;
                int v = vals[start];
                if (v <= 0 || ((blocked >> start) & 1UL) != 0) continue;
                bool q = v == 25;
                if (!q && reachMix == null) continue;
                if (placeFirst) memo.Clear();
                long remaining = budget - nodes;
                if (remaining <= 0) { CapHit = true; break; }
                limit = nodes + remaining / (n - k);
                if (limit <= nodes) limit = nodes + 1;
                ulong m = 1UL << start;
                if (memoOn) memo.Add(m | ((ulong)start << 58));
                Dfs(start, m, v, 1, q);
                if (found) break;
            }
            LastNodes = nodes;
        }

        void Dfs(int cell, ulong mask, int sum, int len, bool allQ)
        {
            if (++nodes > limit) { CapHit = true; return; }
            if (len >= minLen && isTarget[sum] && (allQ || !quarterBars || sum != GameConfig.Dollar))
            {
                if (stopOnFirst) { found = true; return; }
                Record(mask, placeFirst ? start : cell, sum, len);
            }
            if (len >= curMax) return;
            int remainingAfterChild = curMax - len - 1;
            int a = topo.NbrStart[cell];
            int deg = topo.NbrStart[cell + 1] - a;
            // Deterministic pseudo-random neighbour order (matters only when a budget truncates the search).
            int rot = RotTable[(deg << 6) | (int)(((mask ^ (ulong)cell) * 0x9E3779B97F4A7C15UL) >> 58)];
            for (int i = 0; i < deg; i++)
            {
                int j = rot + i;
                if (j >= deg) j -= deg;
                int nb = topo.Nbr[a + j];
                if ((((mask | blocked) >> nb) & 1UL) != 0) continue;
                int v = vals[nb];
                if (v <= 0) continue;
                int ns = sum + v;
                if (ns > 100) continue;
                bool q = allQ && v == 25;
                bool[] rt = q ? reachQ : reachMix;
                if (rt == null || !rt[ns * stride + remainingAfterChild]) continue;
                ulong nm = mask | (1UL << nb);
                if (memoOn && !memo.Add(nm | ((ulong)nb << 58))) continue;
                Dfs(nb, nm, ns, len + 1, q);
                if (found || nodes > limit) return;
            }
        }

        /// <summary>
        /// Long-path sampler (unlimited chains): from every start cell, <see cref="WalksPerCell"/> self-avoiding walks that pick
        /// uniformly among the neighbours that keep some target reachable; every valid target hit beyond ExactLen is recorded.
        /// </summary>
        void Walks(GameState s, bool[] rq, bool[] rmix)
        {
            vals = s.Cells;
            blocked = s.CrateMask;
            int n = topo.Count;
            ulong h = BoardHash();
            for (int st = 0; st < n; st++)
            {
                int v0 = vals[st];
                if (v0 <= 0 || ((blocked >> st) & 1UL) != 0) continue;
                if (v0 != 25 && rmix == null) continue;
                for (int w = 0; w < WalksPerCell; w++)
                {
                    ulong rng = Rng.Seed(h ^ ((ulong)st << 24) ^ ((ulong)w << 8) ^ 0xA5A5UL);
                    ulong mask = 1UL << st;
                    int sum = v0, len = 1, cell = st;
                    bool allQ = v0 == 25;
                    while (len < maxLen)
                    {
                        int a = topo.NbrStart[cell], b = topo.NbrStart[cell + 1];
                        int cnt = 0;
                        int rem = maxLen - len - 1;
                        for (int k = a; k < b; k++)
                        {
                            int nb = topo.Nbr[k];
                            if ((((mask | blocked) >> nb) & 1UL) != 0) continue;
                            int v = vals[nb];
                            if (v <= 0) continue;
                            int ns = sum + v;
                            if (ns > 100) continue;
                            bool q = allQ && v == 25;
                            bool[] rt = q ? rq : rmix;
                            if (rt == null || !rt[ns * stride + rem]) continue;
                            cand[cnt++] = nb;
                        }
                        if (cnt == 0) break;
                        int pick = cand[cnt == 1 ? 0 : Rng.NextInt(ref rng, cnt)];
                        mask |= 1UL << pick;
                        sum += vals[pick];
                        allQ = allQ && vals[pick] == 25;
                        cell = pick;
                        len++;
                        if (len > ExactLen && len >= minLen && isTargetAll[sum] && (allQ || !quarterBars || sum != GameConfig.Dollar))
                            Record(mask, placeFirst ? st : cell, sum, len);
                    }
                }
            }
        }

        void Record(ulong mask, int place, int sum, int len)
        {
            int p = sum == GameConfig.Dollar ? -1 : place;
            ulong key = mask | ((ulong)(p < 0 ? 63 : p) << 58);
            if (!results.Add(key)) return;
            if (Count == Moves.Length) Array.Resize(ref Moves, Moves.Length * 2);
            Moves[Count++] = new Move(mask, p, sum, len);
        }

        /// <summary>Open-addressing set of ulongs with O(1) clear via generation stamps.</summary>
        sealed class LongSet
        {
            ulong[] keys;
            int[] stamp;
            int bits;
            int count;
            int gen = 1;

            public LongSet(int capacity)
            {
                bits = 1;
                while ((1 << bits) < capacity) bits++;
                keys = new ulong[1 << bits];
                stamp = new int[1 << bits];
            }

            public void Clear()
            {
                count = 0;
                gen++;
                if (gen == int.MaxValue) { Array.Clear(stamp, 0, stamp.Length); gen = 1; }
            }

            public bool Add(ulong key)
            {
                if ((count + 1) * 2 > keys.Length) Grow();
                int mask = keys.Length - 1;
                int i = (int)((key * 0x9E3779B97F4A7C15UL) >> (64 - bits));
                while (stamp[i] == gen)
                {
                    if (keys[i] == key) return false;
                    i = (i + 1) & mask;
                }
                stamp[i] = gen;
                keys[i] = key;
                count++;
                return true;
            }

            void Grow()
            {
                ulong[] oldKeys = keys;
                int[] oldStamp = stamp;
                int oldGen = gen;
                bits++;
                keys = new ulong[1 << bits];
                stamp = new int[1 << bits];
                gen = 1;
                count = 0;
                for (int i = 0; i < oldKeys.Length; i++)
                    if (oldStamp[i] == oldGen) Add(oldKeys[i]);
            }
        }
    }
}
