using System;
using System.Collections.Generic;
using CoinChain.Core;
using UnityEngine;

namespace CoinChain.Game
{
    /// <summary>
    /// Campaign data (Levels/campaign.json + Levels/rooms.json, copied into Resources/CoinChainData by the build step so the
    /// files in Levels/ stay the single source) and the player's progress (PlayerPrefs, versioned JSON).
    /// Interface words (uiux-audit C.2): a "room" in data is a <b>place</b> (My Room, Backyard, Tree House, Garage), an item is a
    /// <b>wish</b> with a price in cents. Internal ids (room index, item id) are unchanged so old saves keep what they bought.
    /// </summary>
    public static class Campaign
    {
        [Serializable] public sealed class Item { public string id, name, @short, art; public int price; public float x, y; }
        [Serializable] public sealed class Room { public string name; public bool layers; public Item[] items; }
        [Serializable] sealed class RoomsFile { public int version; public Room[] rooms; }

        public static LevelSet Set;
        public static Room[] Rooms = new Room[0];
        public static int Count => Set != null ? Set.Levels.Count : 0;
        public static int RoomCount => Rooms.Length;
        public const int LevelsPerRoom = 15;

        public static void Load()
        {
            if (Set != null) return;
            var c = Resources.Load<TextAsset>("CoinChainData/campaign");
            Set = c != null ? LevelSet.FromJson(c.text) : new LevelSet();
            if (c == null) Debug.LogError("CoinChain: campaign.json missing from Resources/CoinChainData");
            var r = Resources.Load<TextAsset>("CoinChainData/rooms");
            if (r != null) Rooms = JsonUtility.FromJson<RoomsFile>(r.text).rooms ?? new Room[0];
        }

        public static LevelDefinition Level(int id) { return Set.Levels[Mathf.Clamp(id, 1, Count) - 1]; }
        /// <summary>Place name ("My Room"): rooms.json first (the wish lists), then campaign.json's room names.</summary>
        public static string RoomName(int room)
        {
            if (room >= 1 && room <= Rooms.Length && !string.IsNullOrEmpty(Rooms[room - 1].name)) return Rooms[room - 1].name;
            return room >= 1 && room <= Set.RoomNames.Length ? Set.RoomNames[room - 1] : "Place " + room;
        }
        public static int FirstLevelOfRoom(int room)
        {
            foreach (var L in Set.Levels) if (L.Room == room) return L.Id;
            return 1;
        }
        public static int LastLevelOfRoom(int room)
        {
            int last = 1;
            foreach (var L in Set.Levels) if (L.Room == room) last = L.Id;
            return last;
        }
        public static IEnumerable<LevelDefinition> RoomLevels(int room)
        {
            foreach (var L in Set.Levels) if (L.Room == room) yield return L;
        }
    }

    /// <summary>
    /// Saved progress (save version 2): unlocked level, wins per level, savings (cents), bought wishes, first-session flags and
    /// reactive-hint counters. Level N+1 unlocks when N is won. One currency: savings, earned by wins (Core.Economy) and spent
    /// on wishes. Version 1 saves (stars + "built" items, key cc_progress_v1) are converted on load, never wiped.
    /// </summary>
    public static class Progress
    {
        [Serializable]
        sealed class Data
        {
            public int version = 2;
            public int highest = 1;
            public int[] wins = new int[0];          // times each level was won (0 = never)
            public long savings;                     // cents, spendable
            public long earned;                      // cents, lifetime
            public string[] bought = new string[0];  // "room:itemId" (same keys as the v1 "built" list)
            public bool homeSeen;                    // first session done (home has been shown)
            public int coach;                        // tutorial step flags (Coach.*)
            public int[] hints = new int[8];         // reactive hint counters (Hint.*)
            public string dailyPaid = "";            // yyyyMMdd of the last paid Daily Deal win
            public int migratedFrom;                 // 1 when converted from a v1 star save
            public int migratedStars;                // v1 stars at conversion (for the record)
        }

        [Serializable] sealed class V1 { public int version; public int highest = 1; public int[] stars = new int[0]; public int spent; public string[] built = new string[0]; }

        const string Key = "cc_progress_v2", KeyV1 = "cc_progress_v1";
        static Data d;
        public static string LoadNote = "";

        public static void Load()
        {
            d = null;
            LoadNote = "";
            try
            {
                string j = PlayerPrefs.GetString(Key, "");
                if (!string.IsNullOrEmpty(j)) d = JsonUtility.FromJson<Data>(j);
            }
            catch (Exception e) { Debug.LogWarning("CoinChain progress v2 unreadable: " + e.Message); d = null; }
            if (d == null || d.version != 2)
            {
                d = Migrate();
                Save();
            }
            Normalise();
        }

        /// <summary>Convert a v1 save (stars per level, stars spent on vault items, built items) into savings:
        /// each beaten level credits its level pay, each unspent star becomes $1; bought items keep their ids (the wish in the
        /// same slot). The v1 key is left in place untouched. A missing or unreadable v1 save gives a fresh v2 save.</summary>
        static Data Migrate()
        {
            var n = new Data();
            string j = PlayerPrefs.GetString(KeyV1, "");
            if (string.IsNullOrEmpty(j)) return n;
            V1 o = null;
            try { o = JsonUtility.FromJson<V1>(j); } catch (Exception e) { Debug.LogWarning("CoinChain v1 save unreadable, starting fresh: " + e.Message); }
            if (o == null) { LoadNote = "v1 unreadable"; return n; }
            int stars = 0;
            n.wins = new int[Math.Max(Campaign.Count, o.stars != null ? o.stars.Length : 0)];
            long credit = 0;
            if (o.stars != null)
                for (int i = 0; i < o.stars.Length; i++)
                {
                    int s = Math.Max(0, o.stars[i]);
                    stars += s;
                    if (s > 0) { n.wins[i] = 1; credit += Economy.LevelPay(i + 1); }
                }
            int unspent = Math.Max(0, stars - Math.Max(0, o.spent));
            credit += unspent * 100L;
            n.savings = credit;
            n.earned = credit;
            n.highest = Math.Max(1, o.highest);
            n.bought = o.built ?? new string[0];
            bool played = stars > 0 || n.highest > 1;
            n.homeSeen = played && n.highest > 2;
            if (n.highest > 2) n.coach = ~0;
            n.migratedFrom = 1;
            n.migratedStars = stars;
            LoadNote = "migrated v1: " + stars + " stars, " + o.spent + " spent -> " + Economy.Money(credit);
            Debug.Log("CoinChain progress: " + LoadNote);
            return n;
        }

        static void Normalise()
        {
            if (d.wins == null) d.wins = new int[0];
            if (d.wins.Length < Campaign.Count) Array.Resize(ref d.wins, Campaign.Count);
            if (d.bought == null) d.bought = new string[0];
            if (d.hints == null || d.hints.Length < 8) { var h = new int[8]; if (d.hints != null) Array.Copy(d.hints, h, d.hints.Length); d.hints = h; }
            if (d.savings < 0) d.savings = 0;
            d.highest = Mathf.Clamp(d.highest, 1, Mathf.Max(1, Campaign.Count));
        }

        static void Save() { PlayerPrefs.SetString(Key, JsonUtility.ToJson(d)); PlayerPrefs.Save(); }

        // ------------------------------------------------------------------ levels
        /// <summary>Highest unlocked level id (1-based).</summary>
        public static int Highest => d.highest;
        public static bool Unlocked(int id) { return id <= d.highest; }
        public static bool Beaten(int id) { return id >= 1 && id <= d.wins.Length && d.wins[id - 1] > 0; }
        public static int Wins(int id) { return id >= 1 && id <= d.wins.Length ? d.wins[id - 1] : 0; }
        public static int BeatenCount() { int n = 0; foreach (int w in d.wins) if (w > 0) n++; return n; }
        /// <summary>The level Play starts: the first unbeaten level (or the last level when all are beaten).</summary>
        public static int NextLevel()
        {
            for (int id = 1; id <= Campaign.Count; id++) if (!Beaten(id)) return Mathf.Min(id, d.highest);
            return Campaign.Count;
        }
        public static bool AllBeaten()
        {
            for (int id = 1; id <= Campaign.Count; id++) if (!Beaten(id)) return false;
            return Campaign.Count > 0;
        }
        public static bool RoomUnlocked(int room) { return Unlocked(Campaign.FirstLevelOfRoom(room)); }

        /// <summary>Record a level win and pay it (Core.Economy: first win = pay + bills + change; replay = pay only).</summary>
        public static Economy.Earnings RecordWin(int id, long banked, int movesLeft, out bool firstWin)
        {
            firstWin = !Beaten(id);
            var e = Economy.ForWin(id, banked, movesLeft, firstWin);
            if (id >= 1 && id <= d.wins.Length) d.wins[id - 1]++;
            if (id + 1 > d.highest && id + 1 <= Campaign.Count) d.highest = id + 1;
            d.savings += e.Total;
            d.earned += e.Total;
            Save();
            return e;
        }

        // ------------------------------------------------------------------ savings + wishes
        public static long Savings => d.savings;
        public static long Earned => d.earned;
        public static void Earn(long cents) { d.savings += cents; d.earned += cents; Save(); }

        static string ItemKey(int room, string item) { return room + ":" + item; }
        public static bool Bought(int room, string item) { return Array.IndexOf(d.bought, ItemKey(room, item)) >= 0; }
        public static int RoomBought(int room)
        {
            int n = 0;
            if (room < 1 || room > Campaign.RoomCount) return 0;
            foreach (var it in Campaign.Rooms[room - 1].items) if (Bought(room, it.id)) n++;
            return n;
        }
        public static int TotalBought() { return d.bought.Length; }

        /// <summary>The next wish of a place: the cheapest one not bought yet (list order on ties), or -1 when all are bought.</summary>
        public static int NextWish(int room)
        {
            if (room < 1 || room > Campaign.RoomCount) return -1;
            var items = Campaign.Rooms[room - 1].items;
            int best = -1;
            for (int i = 0; i < items.Length; i++)
                if (!Bought(room, items[i].id) && (best < 0 || items[i].price < items[best].price)) best = i;
            return best;
        }

        public static bool CanBuy(int room, Campaign.Item item)
        {
            return item != null && RoomUnlocked(room) && !Bought(room, item.id) && d.savings >= item.price;
        }

        /// <summary>Any wish in an open place that savings cover now (drives the badge, the win card's Buy button).</summary>
        public static bool AnyAffordable(out int room, out int index)
        {
            room = index = -1;
            for (int r = 1; r <= Campaign.RoomCount; r++)
            {
                if (!RoomUnlocked(r)) continue;
                int i = NextWish(r);
                if (i >= 0 && CanBuy(r, Campaign.Rooms[r - 1].items[i])) { room = r; index = i; return true; }
            }
            return false;
        }

        public static bool Buy(int room, Campaign.Item item)
        {
            if (!CanBuy(room, item)) return false;
            d.savings -= item.price;
            var l = new List<string>(d.bought) { ItemKey(room, item.id) };
            d.bought = l.ToArray();
            Save();
            return true;
        }

        // ------------------------------------------------------------------ first session, tutorial, hints
        public static bool HomeSeen { get => d.homeSeen; set { if (d.homeSeen != value) { d.homeSeen = value; Save(); } } }
        public static bool CoachDone(int flag) { return (d.coach & flag) != 0; }
        public static void SetCoach(int flag) { if ((d.coach & flag) == 0) { d.coach |= flag; Save(); } }
        public static int HintCount(int hint) { return hint >= 0 && hint < d.hints.Length ? d.hints[hint] : 99; }
        public static void CountHint(int hint) { if (hint >= 0 && hint < d.hints.Length) { d.hints[hint]++; Save(); } }
        public static bool DailyPaidToday(string day) { return d.dailyPaid == day; }
        public static void SetDailyPaid(string day) { d.dailyPaid = day; Save(); }
        public static int MigratedFrom => d.migratedFrom;
        public static int MigratedStars => d.migratedStars;

        public static void UnlockAll() { d.highest = Campaign.Count; d.homeSeen = true; d.coach = ~0; Save(); }
        /// <summary>Debug hook for the design comparison (?scene=...): levels 1..beaten won once, savings, bought wishes
        /// ("room:item"), first-session coaching done. Not reachable in normal play.</summary>
        public static void DesignScene(int beaten, long savings, string[] bought)
        {
            d = new Data();
            Normalise();
            for (int i = 0; i < beaten && i < d.wins.Length; i++) d.wins[i] = 1;
            d.highest = Mathf.Min(Campaign.Count, beaten + 1);
            d.savings = savings;
            d.earned = savings;
            d.bought = bought ?? new string[0];
            d.homeSeen = true;
            d.coach = ~0;
            Save();
        }
        public static void Reset() { d = new Data(); Normalise(); Save(); }
        /// <summary>Test hook (?v1save=...): write a v1 star save and convert it as a real old install would.</summary>
        public static void InjectV1(string json)
        {
            PlayerPrefs.DeleteKey(Key);
            PlayerPrefs.SetString(KeyV1, json);
            PlayerPrefs.Save();
            Load();
        }
    }

    /// <summary>Tutorial step flags (Progress.CoachDone / SetCoach).</summary>
    public static class Coach
    {
        public const int ShinyToast = 1 << 0, UndoTip = 1 << 1, FirstWish = 1 << 2, ModesUnlocked = 1 << 3, MapUnlocked = 1 << 4, ModesToast = 1 << 5;
    }

    /// <summary>Reactive hint ids (uiux-audit D.3), each shown at most 3 times.</summary>
    public static class Hint
    {
        public const int TapNoDrag = 0, InvalidSum = 1, OverCap = 2, Diagonal = 3;
        public const int Max = 3;
    }
}
