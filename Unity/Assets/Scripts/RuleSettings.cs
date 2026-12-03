using System;
using CoinChain.Core;
using UnityEngine;

namespace CoinChain.Game
{
    /// <summary>Player-facing rule switches (persisted in PlayerPrefs). Defaults = the simulator's best set.</summary>
    [Serializable]
    public sealed class RuleSettings
    {
        public int ChainCap = 6;              // 0 = unlimited
        public int Bar = (int)BarRule.AnySum;
        public int Payout = (int)StreakPayout.Linear;
        public int Variant = (int)CoinChain.Core.Variant.Compound;
        public int Weights = (int)WeightSet.Mid;
        public int FuelPerBar = 2;
        public bool Sound = true;
        public bool ReduceMotion = false;
        public bool Relaxed = false;          // Free Play with no move limit (no fail state)
        public bool Music = true;             // no music track yet: the switch is stored for the sound pass
        public bool Vibration = true;

        public static readonly int[] ChainCaps = { 5, 6, 8, 10, 0 };
        public static readonly int[] Variants = { (int)CoinChain.Core.Variant.Classic, (int)CoinChain.Core.Variant.Compound };
        public static readonly int[] WeightOrder = { (int)WeightSet.Mid, (int)WeightSet.SmallHeavy, (int)WeightSet.Rich, (int)WeightSet.PennyHeavy };
        public static readonly int[] Fuels = { 1, 2, 3 };

        const string Key = "cc_rules_v1";

        public GameConfig ToConfig()
        {
            return new GameConfig
            {
                Width = 6,
                Height = 7,
                Diagonal = false,
                PlaceOnFirst = false,
                HalfDollar = false,
                MaxChain = ChainCap,
                Bar = (BarRule)Bar,
                Payout = (StreakPayout)Payout,
                Variant = (Variant)Variant,
                Weights = (WeightSet)Weights,
            };
        }

        public bool IsCompound => Variant == (int)CoinChain.Core.Variant.Compound;

        /// <summary>Identifies the rule set for best-score keys and logs (sound excluded).</summary>
        public string RulesKey(bool includeFuel)
        {
            return "cap" + (ChainCap == 0 ? "unl" : ChainCap.ToString()) + "_" + (Bar == 1 ? "4Q" : "any") + "_"
                   + (IsCompound ? "C-" + PayoutName(Payout).Substring(0, 3) : "A") + "_" + WeightName(Weights)
                   + (includeFuel ? "_fuel" + FuelPerBar + (Relaxed ? "_relaxed" : "") : "");
        }

        public string Summary()
        {
            return "chain " + (ChainCap == 0 ? "unlimited" : "2-" + ChainCap) + " · " + (Bar == 1 ? "bar = four 25s" : "bar = any 100")
                   + " · " + (IsCompound ? "Compound " + PayoutName(Payout) : "Classic") + " · " + WeightName(Weights) + " refill";
        }

        public static string CapName(int cap) { return cap == 0 ? "unlimited" : cap.ToString(); }
        public static string PayoutName(int p) { return p == 1 ? "triangular" : p == 2 ? "doubling" : "linear"; }
        public static string WeightName(int w) { return w == 0 ? "small-heavy" : w == 2 ? "rich" : w == 3 ? "penny-heavy" : "mid"; }
        public static string VariantName(int v) { return v == (int)CoinChain.Core.Variant.Compound ? "C Compound" : "A Classic"; }

        public RuleSettings Clone() { return (RuleSettings)MemberwiseClone(); }

        public bool SameRules(RuleSettings o)
        {
            return o != null && o.ChainCap == ChainCap && o.Bar == Bar && o.Payout == Payout && o.Variant == Variant && o.Weights == Weights && o.FuelPerBar == FuelPerBar && o.Relaxed == Relaxed;
        }

        public void ApplyLongChainsPreset()
        {
            ChainCap = 0;
            Bar = (int)BarRule.FourQuarters;
            Payout = (int)StreakPayout.Triangular;
            Variant = (int)CoinChain.Core.Variant.Compound;
        }

        public static RuleSettings Load()
        {
            try
            {
                string j = PlayerPrefs.GetString(Key, "");
                if (!string.IsNullOrEmpty(j)) return JsonUtility.FromJson<RuleSettings>(j) ?? new RuleSettings();
            }
            catch (Exception e) { Debug.LogWarning("settings reset: " + e.Message); }
            return new RuleSettings();
        }

        public void Save()
        {
            PlayerPrefs.SetString(Key, JsonUtility.ToJson(this));
            PlayerPrefs.Save();
        }

        public static int Cycle(int[] options, int current)
        {
            int i = Array.IndexOf(options, current);
            return options[(i + 1 + options.Length) % options.Length];
        }
    }
}
