using System;

namespace CoinChain.Core
{
    /// <summary>A = classic, B = vault tiles, C = compound streak.</summary>
    public enum Variant
    {
        Classic = 0,
        Vault = 1,
        Compound = 2
    }

    public enum WeightSet
    {
        SmallHeavy = 0,
        Mid = 1,
        Rich = 2,
        PennyHeavy = 3
    }

    /// <summary>Which paths that sum to 100 count as a bar.</summary>
    public enum BarRule
    {
        /// <summary>Any valid path summing to exactly 100.</summary>
        AnySum = 0,
        /// <summary>A bar is only exactly four 25c coins; every other path summing to 100 is invalid.</summary>
        FourQuarters = 1
    }

    /// <summary>Variant C: bar payout (multiples of 100) for streak 1, 2, 3, 4, ...</summary>
    public enum StreakPayout
    {
        /// <summary>1, 2, 3, 4 (streak N pays N).</summary>
        Linear = 0,
        /// <summary>1, 3, 6, 10 (streak N pays N(N+1)/2).</summary>
        Triangular = 1,
        /// <summary>1, 2, 4, 8 (streak N pays 2^(N-1)).</summary>
        Doubling = 2
    }

    /// <summary>
    /// All rule switches. Plain mutable class so it serialises easily in Unity; treat as immutable once a game starts.
    /// </summary>
    [Serializable]
    public sealed class GameConfig
    {
        public int Width = 6;
        public int Height = 7;
        /// <summary>false = 4-neighbour (orthogonal), true = 8-neighbour.</summary>
        public bool Diagonal = false;
        /// <summary>false = merged coin goes on the LAST path cell, true = on the FIRST.</summary>
        public bool PlaceOnFirst = false;
        public Variant Variant = Variant.Compound;
        public WeightSet Weights = WeightSet.Mid;
        /// <summary>Adds 50 as a valid chain total (so 50c coins can be created by merges). Refills never spawn 50s.</summary>
        public bool HalfDollar = false;
        public int VaultCount = 3;
        public int MinPath = 2;
        /// <summary>Longest allowed path (number of coins). <see cref="UnlimitedChain"/> (0) = no limit: any simple path
        /// (its length is then bounded only by the board and by the running sum staying at or below 100).</summary>
        public int MaxChain = 10;
        public BarRule Bar = BarRule.AnySum;
        /// <summary>Variant C only: multiplier schedule for a bar banked at streak N.</summary>
        public StreakPayout Payout = StreakPayout.Linear;
        /// <summary>Board shape: bit i set = cell i (row * Width + col) is a hole, not a cell. 0 (default) = full rectangle.
        /// Use <see cref="Topology.For"/> to build the matching topology.</summary>
        public ulong HoleMask;
        /// <summary>Optional refill weights for 1/5/10/25 (overrides <see cref="Weights"/>); null or empty (default) = use the
        /// weight set (Unity deserialises a null array as empty, so empty must mean "not set"). Treated as immutable (shared by
        /// clones).</summary>
        public int[] CustomWeights;

        /// <summary>True when <see cref="CustomWeights"/> is set (non-empty).</summary>
        public bool HasCustomWeights => CustomWeights != null && CustomWeights.Length > 0;

        public const int Dollar = 100;
        public const int UnlimitedChain = 0;

        /// <summary>Coin values that refills can produce, in the same order as the weight arrays.</summary>
        public static readonly int[] RefillValues = { 1, 5, 10, 25 };

        static readonly int[] SmallHeavyWeights = { 45, 30, 20, 5 };
        static readonly int[] MidWeights = { 35, 30, 25, 10 };
        static readonly int[] RichWeights = { 25, 30, 30, 15 };
        static readonly int[] PennyHeavyWeights = { 55, 30, 12, 3 };

        public bool UnlimitedChains => MaxChain <= 0;

        /// <summary>Path-length limit actually enforced (the cell count when chains are unlimited).</summary>
        public int EffectiveMaxChain => MaxChain <= 0 ? Width * Height : MaxChain;

        /// <summary>Weights for 1/5/10/25 (shared array: do not modify).</summary>
        public int[] RefillWeights()
        {
            if (HasCustomWeights) return CustomWeights;
            switch (Weights)
            {
                case WeightSet.SmallHeavy: return SmallHeavyWeights;
                case WeightSet.Rich: return RichWeights;
                case WeightSet.PennyHeavy: return PennyHeavyWeights;
                default: return MidWeights;
            }
        }

        public int[] Targets()
        {
            return HalfDollar ? new[] { 5, 10, 25, 50, 100 } : new[] { 5, 10, 25, 100 };
        }

        /// <summary>Largest coin value that can sit on the board (used for pruning only).</summary>
        public int MaxCoinValue => HalfDollar ? 50 : 25;

        /// <summary>Bar multiplier for a bar banked at <paramref name="streak"/> (variant C; 1 for every other variant).</summary>
        public int StreakMultiplier(int streak)
        {
            if (Variant != Variant.Compound || streak <= 1) return 1;
            switch (Payout)
            {
                case StreakPayout.Triangular: return streak * (streak + 1) / 2;
                case StreakPayout.Doubling: return streak >= 31 ? int.MaxValue / 200 : 1 << (streak - 1);
                default: return streak;
            }
        }

        public double ExpectedRefillValue()
        {
            int[] w = RefillWeights();
            double total = 0, ev = 0;
            for (int i = 0; i < w.Length; i++) { total += w[i]; ev += w[i] * RefillValues[i]; }
            return ev / total;
        }

        public GameConfig Clone()
        {
            return (GameConfig)MemberwiseClone();
        }

        public void Validate()
        {
            if (Width < 2 || Height < 2) throw new ArgumentException("Board must be at least 2x2.");
            if (Width * Height > 58) throw new ArgumentException("Board may have at most 58 cells (64-bit masks with a 6-bit cell tag).");
            if (MinPath < 2 || (MaxChain > 0 && (MaxChain < MinPath || MaxChain > 58))) throw new ArgumentException("Bad path length limits.");
            if (Variant == Variant.Vault && (VaultCount < 0 || VaultCount >= Width * Height)) throw new ArgumentException("Bad vault count.");
            if (HoleMask != 0)
            {
                ulong all = (1UL << (Width * Height)) - 1;
                if ((HoleMask & ~all) != 0) throw new ArgumentException("Hole mask has bits outside the board.");
                if (Rules.PopCount(all & ~HoleMask) < 2) throw new ArgumentException("Board needs at least two non-hole cells.");
            }
            if (HasCustomWeights)
            {
                if (CustomWeights.Length != RefillValues.Length) throw new ArgumentException("CustomWeights needs one weight per refill value (1/5/10/25).");
                int t = 0;
                foreach (int w in CustomWeights) { if (w < 0) throw new ArgumentException("Negative refill weight."); t += w; }
                if (t <= 0) throw new ArgumentException("Refill weights sum to zero.");
            }
        }

        public static string WeightName(WeightSet w)
        {
            switch (w)
            {
                case WeightSet.SmallHeavy: return "small-heavy 45/30/20/5";
                case WeightSet.Rich: return "rich 25/30/30/15";
                case WeightSet.PennyHeavy: return "penny-heavy 55/30/12/3";
                default: return "mid 35/30/25/10";
            }
        }

        public override string ToString()
        {
            string v = Variant == Variant.Classic ? "A" : Variant == Variant.Vault ? "B" : "C";
            return v + " " + Width + "x" + Height + " " + (Diagonal ? "8n" : "4n") + " " + (PlaceOnFirst ? "first" : "last") + " "
                   + Weights + (HalfDollar ? " +50" : "") + " chain " + (UnlimitedChains ? "unl" : MaxChain.ToString())
                   + (Bar == BarRule.FourQuarters ? " 4Q" : " any100")
                   + (Variant == Variant.Compound ? " " + Payout : "")
                   + (HasCustomWeights ? " w" + string.Join("/", CustomWeights) : "")
                   + (HoleMask != 0 ? " holes " + Rules.PopCount(HoleMask) : "");
        }
    }
}
