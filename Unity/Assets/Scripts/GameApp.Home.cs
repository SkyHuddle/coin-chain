using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using CoinChain.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoinChain.Game
{
    /// <summary>
    /// Home = layout "home" (_home_base.json): the place's background with its bought wishes anchored to the art (nx / ny of
    /// the art rect, from Tools/art-sources.json "places"), the wish tag (price tag on the wall: name, price, "$x of $y", bar),
    /// savings pill, gear, place name, the primary Level button and the launcher bar (Map from L3, Wish List, Daily Deal and
    /// Free Play from L5; locked entries desaturated with a padlock and "Level N", badges top-right). Also the Wish List
    /// sheet (wishlist), the buy card (buy_wish), the first-purchase coach, pause (pause) and settings (settings).
    /// </summary>
    public sealed partial class GameApp
    {
        const int MapUnlockLevel = 3, ModesUnlockLevel = 5;

        Layout homeL;
        RectTransform homeCoach;
        TextMeshProUGUI homeCoachText;
        readonly Dictionary<string, Launch> launches = new Dictionary<string, Launch>();
        readonly List<LNode> placeItems = new List<LNode>();
        int tagRoom = -1, tagIndex = -1, drawnRoom = -1;
        float levelBreath;
        bool homeCoachOn;

        sealed class Launch { public string Id, Name, Icon, Label; public UiButton Btn; public Image Lock, Badge; public TextMeshProUGUI BadgeText; public int Unlock; public bool WasBadge; }

        // wish list + buy card
        Popup wishPop, buyPop;
        int wishRoom = 1, buyCardRoom = -1, buyCardIndex = -1;
        bool buyGuided;
        public int Purchases;
        readonly List<LNode> wishRowNodes = new List<LNode>();

        // ================================================================== home

        void BuildHome()
        {
            homeL = NewLayout("home", viewLayer, true);
            homeRoot = homeL.Root;
            homeRoot.name = "Home";
            homeGroup = Ui.Group(homeRoot.gameObject);
            // owner review: frame the room on its back wall and furniture (the art is cropped by the importer; a little left)
            homeL.Patch("bg", "focus", new List<object> { 0.5, 0.0 });
            // round 2: the full art width on the tall profile, top aligned; only the floor is cropped (gen13 mock-home2-placed)
            homeL.Relayout();
            homeL.Show("item_espresso", false);
            homeL.Show("item_plant", false);
            // savings pill (round 2): the jar overlaps the pill's left end and stays whole, 16 pt inside the left safe edge
            // (topbar inset 16 + pill x 30 - jar 30 = jar left at 16; 60 pt like gen13 mock-home2); the amount follows it
            homeL.Patch("savings", "x", 30.0);
            homeL.Patch("savings_icon", "x", -30.0);
            homeL.Patch("savings_icon", "y", -4.0);
            homeL.Patch("savings_icon", "w", 60.0); homeL.Patch("savings_icon", "h", 60.0);
            homeL.Patch("savings_amount", "x", 38.0);
            // "My Place" tab (round 2): left edge on the pill's left edge, 8 pt under it (pill bottom 56 + 8)
            homeL.Patch("place_label", "x", 46.0);
            homeL.Patch("place_label", "y", 64.0);
            homeL.Patch("place_label", "h", 30.0);
            // wish tag (round 2): the compact paper bubble of gen13 mock-home2-empty, about 150 x 70 pt plus its pointer;
            // one-line name (ExtraBold 15), "$x of $y" (13) and a 6 pt bar; no price line, no tape
            homeL.Patch("wish_tag", "sprite", "tag_bubble");
            homeL.Patch("wish_tag", "w", 150.0); homeL.Patch("wish_tag", "h", 92.0);
            homeL.Patch("wish_tag", "rotate", 0.0);
            homeL.Patch("wish_tag", "elev", "~");
            homeL.Patch("tag_name", "y", 10.0); homeL.Patch("tag_name", "h", 20.0);
            homeL.Patch("tag_name", "style_over", new Dictionary<string, object> { { "size", 15.0 }, { "line", 18.0 } });
            homeL.Patch("tag_caption", "y", 32.0); homeL.Patch("tag_caption", "h", 16.0);
            homeL.Patch("tag_caption", "color", "ink_muted");
            homeL.Patch("tag_bar", "y", 54.0); homeL.Patch("tag_bar", "h", 6.0);
            homeL.Patch("tag_bar", "insetx", new List<object> { 18.0, 18.0 });
            homeL.Relayout();
            homeL["savings"].Rt.name = "SavingsPill";
            // "My Place" on a small paper-tape tab
            var pl = homeL["place_label"];
            placeTab = Ui.Image("PlaceTab", homeL.Root, Theme.S("tab_yellow"));
            placeTab.type = Image.Type.Sliced;
            placeTab.transform.SetSiblingIndex(pl.Rt.GetSiblingIndex());
            homeL["place_label"].Rt.name = "PlaceName";
            Wire(homeL, "gear", "Settings", OpenSettings);
            Wire(homeL, "level_btn", "LevelButton", PlayNext);
            Wire(homeL, "wish_tag", "WishTag", TagTap);
            homeL.Show("tag_price", false);
            homeL.Show("nav_daily_badge", false);
            homeL.Show("nav_free_lock", false);
            AddLaunch("nav_map", "LaunchMap", "Map", "nav_map_icon", "nav_map_label", MapUnlockLevel, ShowMap);
            AddLaunch("nav_wish", "LaunchWishList", "Wish List", "nav_wish_icon", "nav_wish_label", 0, () => OpenWishList(CurrentPlace()));
            AddLaunch("nav_daily", "LaunchDailyDeal", "Daily Deal", "nav_daily_icon", "nav_daily_label", ModesUnlockLevel, OpenDailyPopup);
            // round 2: the Free Play tab opens the Free Play popup (best run, move limit, Play, and "Resume run" when a run
            // was left via Home)
            AddLaunch("nav_free", "LaunchFreePlay", "Free Play", "nav_free_icon", "nav_free_label", ModesUnlockLevel, () => { Progress.SetCoach(Coach.ModesUnlocked); OpenFreePlayPopup(); });
            // first-purchase coach: a coach bubble under the wish tag
            homeCoach = Ui.Rect("HomeCoach", homeRoot);
            homeCoach.anchorMin = homeCoach.anchorMax = new Vector2(0, 1);
            homeCoach.pivot = new Vector2(0.5f, 1f);
            homeCoach.sizeDelta = new Vector2(280, 104);
            homeCoach.localEulerAngles = new Vector3(0, 0, 1f);
            var sh = Theme.Has("coach_bubble__paper") ? Ui.Image("Shadow", homeCoach, Theme.S("coach_bubble__paper"), Theme.C("navy")) : null;
            if (sh != null) { var pad = Theme.I("coach_bubble__paper").Pad * 104f / Theme.I("coach_bubble").BodyH; Ui.PlaceCentre(sh.rectTransform, 140 + 1, 52 + 2, 280 + 2 * pad, 104 + 2 * pad); }
            var bub = Ui.Image("Bubble", homeCoach, Theme.S("coach_bubble"));
            Ui.PlaceCentre(bub.rectTransform, 140, 52, 280, 104);
            bub.rectTransform.localScale = new Vector3(1, -1, 1);          // tail up, toward the tag
            var trt = Ui.Rect("Text", homeCoach);
            Ui.Place(trt, 24, 30, 232, 56);
            homeCoachText = TextKit.Make(trt, Theme.Type("body_l", ctx.Compact));
            homeCoachText.text = "Your first wish.\nTap it to buy.";
            homeCoachText.alignment = TextAlignmentOptions.Center;
            homeCoach.gameObject.SetActive(false);
        }

        UnityEngine.UI.Image placeTab, tagBubble, tagBubbleShadow;

        void AddLaunch(string id, string objectName, string name, string icon, string label, int unlock, Action open)
        {
            var l = new Launch { Id = id, Name = name, Icon = icon, Label = label, Unlock = unlock };
            l.Btn = Wire(homeL, id, objectName, null);
            var ic = homeL[icon];
            l.Lock = Ui.Image("Padlock", ic.Rt, Theme.S("node_padlock"));
            l.Lock.preserveAspect = true;
            l.Badge = Ui.Image("Badge", ic.Rt, Theme.S("badge"));
            var brt = Ui.Rect("Text", l.Badge.rectTransform);
            Ui.Stretch(brt);
            var st = Theme.Type("caption", ctx.Compact);
            st.Color = Color.white; st.Tracking = 0; st.StrokeW = 1; st.StrokeColor = Theme.C("coral_ink");
            l.BadgeText = TextKit.Make(brt, st);
            l.BadgeText.alignment = TextAlignmentOptions.Center;
            l.Btn.OnClick = () =>
            {
                if (!LaunchOpen(l))
                {
                    Toast("Unlocks at level " + l.Unlock, 1.8f);
                    var rt = l.Btn.transform as RectTransform;
                    Vector2 p0 = rt.anchoredPosition;
                    if (!Motion.Reduce) Tween.Run(0.3f, k => rt.anchoredPosition = p0 + new Vector2(Mathf.Sin(k * 40f) * 6f * (1f - k), 0), () => rt.anchoredPosition = p0, rt);
                    return;
                }
                if (name == "Map") Progress.SetCoach(Coach.MapUnlocked);
                open();
            };
            launches[name] = l;
        }

        static bool LaunchOpen(Launch l) { return l.Unlock <= 0 || Progress.Beaten(l.Unlock) || Progress.Highest > l.Unlock; }

        void PlayNext()
        {
            if (Progress.AllBeaten()) { ShowMap(); return; }
            StartLevel(Progress.NextLevel(), false);
        }

        static string PlaceBg(int room)
        {
            foreach (var p in Theme.Places) if (p.Room == room) return p.Bg;
            return "bg_home";
        }

        void RefreshHome()
        {
            if (homeL == null) return;
            int room = CurrentPlace();
            homeL.Text("savings_amount", Ui.Tab(Ui.Money(Progress.Savings)));
            homeL.Text("place_label", Campaign.RoomName(room));
            PlaceTabFit();
            homeL.Text("level_btn", Progress.AllBeaten() ? "Market Street" : "Level " + Progress.NextLevel());
            SetPlaceBg(room);
            DrawPlace(room, -1);
            // next-wish tag: the cheapest unbought wish of the current place (or any open place)
            int idx = Progress.NextWish(room);
            int r = room;
            if (idx < 0) for (int q = 1; q <= Campaign.RoomCount && idx < 0; q++) if (Progress.RoomUnlocked(q)) { idx = Progress.NextWish(q); r = q; }
            tagRoom = idx >= 0 ? r : -1;
            tagIndex = idx;
            homeL.Show("wish_tag", idx >= 0);
            if (idx >= 0)
            {
                var it = Campaign.Rooms[r - 1].items[idx];
                homeL.Text("tag_name", it.name);
                homeL.Text("tag_price", Ui.Money(it.price));
                homeL.Text("tag_caption", Ui.Money(Math.Min(Progress.Savings, it.price)) + " of " + Ui.Money(it.price));
                homeL.SetValue("tag_bar", Progress.Savings / (float)Math.Max(1, it.price));
            }
            AnchorWishTag(r, idx);
            // the tag and the room's wishes share the art as parent: the tag stays on top
            homeL.Rt("wish_tag").SetAsLastSibling();
            // launcher: locks, captions, badges
            foreach (var l in launches.Values)
            {
                bool open = LaunchOpen(l);
                var ic = homeL[l.Icon];
                // locked: desaturated 70% at 60% opacity, padlock at the icon's top-right, the name dimmed (a tap tells
                // the unlock level: "Unlocks at level N")
                if (!open) { ic.Img.material = UiShaders.Desat(0.7f); ic.Img.color = new Color(1, 1, 1, 0.6f); }
                else { ic.Img.material = null; ic.Img.color = Color.white; }
                l.Lock.enabled = !open;
                float lsz = 20f;
                Ui.PlaceCentre(l.Lock.rectTransform, ic.R.width - 2f, 4f, lsz, lsz);
                homeL.Text(l.Label, l.Name);
                var lab = homeL[l.Label];
                if (lab.Text != null) lab.Text.color = open ? Pal.Ink : Pal.Muted;
                bool badge = false;
                string count = "";
                if (open && l.Name == "Wish List" && Progress.AnyAffordable(out _, out _)) { badge = true; count = "1"; }
                if (open && l.Name == "Map" && !Progress.CoachDone(Coach.MapUnlocked)) badge = true;
                if (open && l.Name == "Daily Deal" && !Progress.DailyPaidToday(DailyDay())) { badge = true; count = "1"; }
                if (open && l.Name == "Free Play" && !Progress.CoachDone(Coach.ModesUnlocked)) badge = true;
                l.Badge.sprite = Theme.S(count.Length > 0 ? "badge" : "dot");
                float bs = count.Length > 0 ? 24f : 12f;
                Ui.PlaceCentre(l.Badge.rectTransform, ic.R.width - 2f, 4f, bs, bs);
                l.BadgeText.text = count;
                l.Badge.gameObject.SetActive(badge);
                if (badge && !l.WasBadge && !Motion.Reduce)
                {
                    // badge pop-in 0 -> 1.2 -> 1 in 240 ms (F.16)
                    var b = l.Badge.rectTransform;
                    Tween.Run(0.24f, k => b.localScale = Vector3.one * (k < 0.6f ? Mathf.Lerp(0f, 1.2f, k / 0.6f) : Mathf.Lerp(1.2f, 1f, (k - 0.6f) / 0.4f)), () => b.localScale = Vector3.one, b);
                }
                l.WasBadge = badge;
            }
            bool anyAfford = Progress.AnyAffordable(out _, out _);
            levelBreath = anyAfford ? 0f : 1f;
            if (LaunchOpen(launches["Daily Deal"]) && !Progress.CoachDone(Coach.ModesToast) && Progress.HomeSeen && screenName == "home" && !inGame)
            {
                Progress.SetCoach(Coach.ModesToast);
                Toast("Daily Deal and Free Play are open.", 2.4f);
            }
        }

        /// <summary>The place's art; round 4: a place can zoom its art from the top centre (the gen14 Workshop: 1.10), and the
        /// wishes follow the art rect.</summary>
        void SetPlaceBg(int room)
        {
            if (homeL["bg"].SpriteId != PlaceBg(room)) homeL.SetSprite("bg", PlaceBg(room));
            float pz = 1f;
            foreach (var p in Theme.Places) if (p.Room == room) pz = p.Zoom;
            homeL.Patch("bg", "zoom", (double)pz);
            homeL.Relayout();
        }

        void PlaceTabFit()
        {
            var pl = homeL["place_label"];
            if (placeTab == null || pl == null) return;
            float w = Mathf.Ceil(TextKit.Width(pl.Text.text, Theme.Type("body_l", ctx.Compact)) + 32f);
            if (Mathf.Abs(pl.R.width - w) > 0.5f) { homeL.Patch("place_label", "w", (double)w); homeL.Relayout(); }
            float h = pl.R.height;
            var ti = Theme.I("tab_yellow");
            if (ti != null) placeTab.pixelsPerUnitMultiplier = ti.BodyH / (h * Theme.Scale);
            // the tab's left edge on the pill's left edge (no rotation, so the edges line up)
            Ui.Place(placeTab.rectTransform, pl.R.x, pl.R.y, pl.R.width, h);
            placeTab.rectTransform.localEulerAngles = Vector3.zero;
        }

        /// <summary>Round 3: the tag shows what you are saving for (a 40 pt thumbnail of the wish at its left, name, "$x of
        /// $y", bar) and points at the next wish's spot ring. Its place is chosen among a few candidates (above-left /
        /// above-right of the ring, raised up to 80 pt, or under it) by how little it covers: the art's busy map (furniture,
        /// frames, plants) from the importer, the bought wishes, and how far the pointer would miss the ring. A raised tag
        /// gets a dotted leader down to the ring. Clamped 16 pt inside the screen, clear of the top bar and the Level button.
        /// Falls back to the layout position when the wish has no art in the room.</summary>
        void AnchorWishTag(int room, int idx)
        {
            var tag = homeL["wish_tag"];
            Theme.PlacePart part = null;
            string wishSprite = null;
            if (idx >= 0)
                foreach (var p in Theme.Places)
                    if (p.Room == room)
                    {
                        List<Theme.PlacePart> parts;
                        if (p.Items.TryGetValue(Campaign.Rooms[room - 1].items[idx].id, out parts) && parts != null && parts.Count > 0) { part = parts[0]; wishSprite = part.Sprite; }
                    }
            // the bubble is drawn by two child images so it can be mirrored without mirroring the text
            if (tagBubble == null)
            {
                tag.Img.color = new Color(1, 1, 1, 0);
                if (Theme.Has("tag_bubble__paper"))
                {
                    tagBubbleShadow = Ui.Image("BubbleShadow", tag.Rt, Theme.S("tag_bubble__paper"), Theme.C("navy", 0.18f));
                    tagBubbleShadow.raycastTarget = false;
                    tagBubbleShadow.transform.SetAsFirstSibling();
                }
                tagBubble = Ui.Image("Bubble", tag.Rt, Theme.S("tag_bubble"));
                tagBubble.raycastTarget = false;
                tagBubble.transform.SetSiblingIndex(tagBubbleShadow != null ? 1 : 0);
                tagThumb = Ui.Image("Thumb", tag.Rt, null);
                tagThumb.preserveAspect = true;
                tagThumb.raycastTarget = false;
                tagChip = Ui.Image("BuyChip", tag.Rt, Art.RoundRect, Theme.C("green"));
                tagChip.type = Image.Type.Sliced;
                tagChip.pixelsPerUnitMultiplier = 13f / 11f;
                tagChip.raycastTarget = false;
                var crt = Ui.Rect("Text", tagChip.rectTransform);
                Ui.Stretch(crt);
                var cst = Theme.Type("caption", ctx.Compact);
                cst.Color = Color.white; cst.Tracking = 0f; cst.StrokeW = 1f; cst.StrokeColor = Theme.C("green_ink");
                var ct = TextKit.Make(crt, cst);
                ct.text = "Buy";
                ct.alignment = TextAlignmentOptions.Center;
            }
            // contents and size: thumbnail 40 pt at the left (when the wish has art), text to its right; up to 190 pt wide,
            // a long name wraps to two lines
            if (idx >= 0) { var ts = WishThumb(room, idx); if (ts != null && ts != "obj_bag") wishSprite = ts; }
            bool thumb = wishSprite != null && Theme.Has(wishSprite);
            tagThumb.enabled = thumb;
            if (thumb) tagThumb.sprite = Theme.S(wishSprite);
            float textX = thumb ? 58f : 14f;
            string nm = idx >= 0 ? Campaign.Rooms[room - 1].items[idx].name : "";
            var nst = StyleOfTagName();
            float nameW = TextKit.Width(nm, nst);
            float capW = TextKit.Width(homeL["tag_caption"].Text != null ? homeL["tag_caption"].Text.text : "", Theme.Type("caption", ctx.Compact));
            // the bubble art's visible edge sits a few pt inside its rect: 22 pt clear on the right
            float tw = Mathf.Clamp(Mathf.Ceil(textX + Mathf.Max(Mathf.Max(nameW, capW), 84f) + 22f), 150f, 190f);
            bool twoLines = textX + nameW + 22f > tw && nm.IndexOf(' ') > 0;
            if (twoLines) homeL.Text("tag_name", TwoLines(nm, tw - textX - 22f, "body_l"));
            float nameH = twoLines ? 38f : 20f;
            float bodyH = 74f + (twoLines ? 18f : 0f);
            float th = bodyH + 18f;                           // the pointer adds about 18 pt under the body
            homeL.Patch("wish_tag", "w", (double)tw); homeL.Patch("wish_tag", "h", (double)th);
            bool affordable = idx >= 0 && Progress.Savings >= Campaign.Rooms[room - 1].items[idx].price;
            var art = homeL.RectOf("bg.art");
            bool mirror = false, below = false;
            ClearLeader();
            if (part == null || art.width <= 0 || room != CurrentPlace() || nextRingRect.width <= 0)
            {
                foreach (var k in new[] { "nx", "ny", "pivot", "y", "x", "parent", "anchor" }) homeL.Patch("wish_tag", k, null);
                homeL.Relayout();
            }
            else
            {
                // round 4: the tag sits right by its ring, 8 pt away, pointer on the ring centre: directly above for floor
                // and furniture spots (pointer down), directly below for wall and overhead spots (pointer up). It keeps
                // clear of the savings pill, the place tab, the gear, the Level button and the launcher; when the preferred
                // side would hit one of them (or the screen edge) the other side is used. No leader lines.
                var ring = nextRingRect;
                const float tipShare = 0.13f;     // the sprite's pointer tip at 13% of its width, at the end of the pointer
                const float gapPt = 8f;
                var blocks = new List<Rect>();
                foreach (var id in new[] { "savings", "savings_icon", "place_label", "gear", "level_btn", "nav" })
                {
                    var bn = homeL[id];
                    if (bn != null && bn.Rt != null && bn.Rt.gameObject.activeInHierarchy) { var r0 = bn.R; blocks.Add(new Rect(r0.x - 6f, r0.y - 6f, r0.width + 12f, r0.height + 12f)); }
                }
                float bestScore = float.MaxValue; float bx = 0, by = 0; bool bm = false, bb = false;
                float levelTop = homeL["level_btn"].R.y;
                foreach (bool under in new[] { nextRingWall, !nextRingWall })
                    foreach (bool m in new[] { ring.center.x > ctx.W / 2f, ring.center.x <= ctx.W / 2f })
                    foreach (float extra in new[] { 0f, 8f, 16f })      // the pointer may stand off at most 24 pt from the ring
                    {
                        float tipX = ring.center.x;
                        float x0 = m ? tipX - (1f - tipShare) * tw : tipX - tipShare * tw;
                        float y0 = under ? ring.yMax + gapPt + extra : ring.y - gapPt - extra - th;
                        // a spot hidden behind the Level button (compact): the tag sits just above the button
                        if (!under && ring.y > levelTop - 4f) y0 = levelTop - 8f - th - extra;
                        float cx = Mathf.Clamp(x0, 16f, ctx.W - 16f - tw);
                        var r = new Rect(cx, y0, tw, th);
                        float hit = 0f;
                        foreach (var b in blocks) hit += Overlap(r, b);
                        if (r.y < ctx.Safe.y + 4f || r.yMax > ctx.H - 4f) hit += 10000f;
                        float score = hit * 10f + Mathf.Abs(cx - x0) * 2f + (under == nextRingWall ? 0f : 40f) + (m == (ring.center.x > ctx.W / 2f) ? 0f : 5f) + extra;
                        if (score < bestScore) { bestScore = score; bx = cx; by = y0; bm = m; bb = under; }
                    }
                mirror = bm; below = bb;
                homeL.Patch("wish_tag", "nx", "~"); homeL.Patch("wish_tag", "ny", "~");
                homeL.Patch("wish_tag", "parent", "screen");
                homeL.Patch("wish_tag", "anchor", "tl"); homeL.Patch("wish_tag", "pivot", "tl");
                homeL.Patch("wish_tag", "x", (double)bx); homeL.Patch("wish_tag", "y", (double)by);
                homeL.Relayout();
                // correct by the resolved position (the screen's y origin may be the safe top)
                float dx = tag.R.x - bx, dy = tag.R.y - by;
                if (Mathf.Abs(dy) > 0.5f || Mathf.Abs(dx) > 0.5f)
                {
                    homeL.Patch("wish_tag", "x", (double)(bx - dx)); homeL.Patch("wish_tag", "y", (double)(by - dy));
                    homeL.Relayout();
                }
            }
            tagBaseY = tag.Rt.anchoredPosition.y;
            tag.Rt.localScale = Vector3.one;
            var br = tagBubble.rectTransform;
            Ui.PlaceCentre(br, tw / 2f, th / 2f, tw, th);
            br.localScale = new Vector3(mirror ? -1 : 1, below ? -1 : 1, 1);
            // the content follows the bubble's body (below the pointer when turned over)
            float shift = below ? 18f : 0f;
            if (thumb) Ui.PlaceCentre(tagThumb.rectTransform, 10f + 20f, shift + bodyH / 2f, 40f, 40f);
            homeL.Patch("tag_name", "insetx", new List<object> { (double)textX, 18.0 });
            homeL.Patch("tag_caption", "insetx", new List<object> { (double)textX, 18.0 });
            homeL.Patch("tag_bar", "insetx", new List<object> { (double)textX, 22.0 });
            homeL.Patch("tag_name", "y", (double)(12f + shift)); homeL.Patch("tag_name", "h", (double)nameH);
            homeL.Patch("tag_caption", "y", (double)(12f + nameH + 2f + shift));
            homeL.Patch("tag_bar", "y", (double)(12f + nameH + 24f + shift));
            homeL.Patch("tag_name", "align", "left"); homeL.Patch("tag_caption", "align", thumb ? "left" : "center");
            if (!thumb) homeL.Patch("tag_name", "align", "center");
            homeL.Relayout();
            // affordable: a small green "Buy" chip on the tag's top-right corner (the tag hops every 4 s, see Update)
            tagChip.gameObject.SetActive(affordable);
            tagAffordable = affordable;
            Ui.PlaceCentre(tagChip.rectTransform, tw - 26f, shift + 2f, 48f, 24f);
            tagChip.transform.SetAsLastSibling();
            if (tagBubbleShadow != null)
            {
                var bi = Theme.I("tag_bubble");
                var si = Theme.I("tag_bubble__paper");
                float pad = si != null && bi != null ? si.Pad * th / bi.BodyH : 6f;
                var sr = tagBubbleShadow.rectTransform;
                Ui.PlaceCentre(sr, tw / 2f + 1f, th / 2f + 2f, tw + 2f * pad, th + 2f * pad);
                sr.localScale = new Vector3(mirror ? -1 : 1, below ? -1 : 1, 1);
            }
        }

        UnityEngine.UI.Image tagThumb, tagChip;
        bool tagAffordable;
        float tagBaseY;
        Rect nextRingRect;
        bool nextRingWall;
        RectTransform nextRing;
        readonly List<GameObject> leaderDots = new List<GameObject>();

        static float Overlap(Rect a, Rect b)
        {
            float w = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.x, b.x), h = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.y, b.y);
            return w > 0 && h > 0 ? w * h : 0f;
        }

        void ClearLeader() { foreach (var g in leaderDots) if (g != null) Destroy(g); leaderDots.Clear(); }

        void DrawLeader(Vector2 a, Vector2 b)
        {
            float len = Vector2.Distance(a, b);
            int n = Mathf.Max(1, Mathf.FloorToInt(len / 9f));
            for (int i = 1; i < n; i++)
            {
                var p = Vector2.Lerp(a, b, i / (float)n);
                var d = Ui.Image("LeaderDot", homeL.Root, Art.Circle, new Color(1, 1, 1, 0.85f));
                d.raycastTarget = false;
                Ui.PlaceCentre(d.rectTransform, p.x, p.y, 4f, 4f);
                d.transform.SetSiblingIndex(homeL.Rt("wish_tag").GetSiblingIndex());
                leaderDots.Add(d.gameObject);
            }
        }

        /// <summary>Round 3: the tag or the ring opens the buy card when the wish is affordable, else the Wish List.</summary>
        void TagTap()
        {
            if (tagRoom <= 0) return;
            var it = Campaign.Rooms[tagRoom - 1].items[tagIndex];
            if (Progress.Savings >= it.price || homeCoachOn) OpenBuyCard(tagRoom, tagIndex, homeCoachOn);
            else OpenWishList(tagRoom);
        }

        Theme.Style StyleOfTagName()
        {
            var st = Theme.Type("body_l", ctx.Compact);
            st.Size = 15f; st.Line = 18f;
            return st;
        }

        /// <summary>Break a name onto two lines when it does not fit (the tag is narrow): "Record\nplayer".</summary>
        string TwoLines(string s, float width, string style)
        {
            var st = Theme.Type(style, ctx.Compact);
            if (TextKit.Width(s, st) <= width || s.IndexOf(' ') < 0) return s;
            int best = -1;
            float bestW = float.MaxValue;
            for (int i = 0; i < s.Length; i++)
                if (s[i] == ' ')
                {
                    float w = Mathf.Max(TextKit.Width(s.Substring(0, i), st), TextKit.Width(s.Substring(i + 1), st));
                    if (w < bestW) { bestW = w; best = i; }
                }
            return best < 0 ? s : s.Substring(0, best) + "\n" + s.Substring(best + 1);
        }

        void Update()
        {
            UpdateMapNodeFade();
            // the next wish's spot ring pulses in scale 0.95 <-> 1.05 over 2 s (still with Reduce motion and in scenes)
            if (nextRing != null)
                nextRing.localScale = Vector3.one * (Motion.Reduce || SceneMode ? 1f : 1f + 0.05f * Mathf.Sin(Time.unscaledTime * Mathf.PI));
            // an affordable wish's tag hops gently every 4 s
            if (homeL != null && tagChip != null && homeRoot.gameObject.activeSelf)
            {
                var trt = homeL.Rt("wish_tag");
                float hop = 0f;
                if (tagAffordable && !Motion.Reduce && !SceneMode)
                {
                    float t = Mathf.Repeat(Time.unscaledTime, 4f);
                    if (t < 0.5f) hop = Mathf.Sin(t / 0.5f * Mathf.PI) * 6f;
                }
                trt.anchoredPosition = new Vector2(trt.anchoredPosition.x, tagBaseY + hop);
            }
            // idle breathing of the Level button once no wish is affordable (1.00 <-> 1.02 over 2.4 s)
            if (homeL != null && homeRoot.gameObject.activeSelf && !Motion.Reduce && levelBreath > 0f)
            {
                var b = homeL.Rt("level_btn");
                if (!Tween.Busy(homeL.Btn("level_btn"))) b.localScale = Vector3.one * (1f + 0.01f + 0.01f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f / 2.4f));
            }
        }

        /// <summary>The place's wishes on its art: bought ones placed (bottom-centre on the art, width from the art), unbought
        /// ones not drawn (the tag shows the next one). Object names "Wish_&lt;id&gt;".</summary>
        void DrawPlace(int room, int justBought)
        {
            foreach (var n in placeItems) homeL.Remove(n);
            placeItems.Clear();
            if (nextRing != null) { Destroy(nextRing.gameObject); nextRing = null; }
            nextRingRect = new Rect();
            drawnRoom = room;
            if (room < 1 || room > Campaign.RoomCount) return;
            Theme.Place place = null;
            foreach (var p in Theme.Places) if (p.Room == room) place = p;
            if (place == null) return;
            var R = Campaign.Rooms[room - 1];
            var parts = new List<KeyValuePair<Theme.PlacePart, int>>();
            for (int i = 0; i < R.items.Length; i++)
            {
                var it = R.items[i];
                List<Theme.PlacePart> pl;
                if (!place.Items.TryGetValue(it.id, out pl) || pl == null) continue;   // placeholder hook: art not shipped yet
                foreach (var part in pl) parts.Add(new KeyValuePair<Theme.PlacePart, int>(part, i));
            }
            parts.Sort((a, b) => a.Key.Ny.CompareTo(b.Key.Ny));
            foreach (var kv in parts)
            {
                var part = kv.Key;
                bool bought = Progress.Bought(room, R.items[kv.Value].id);
                // round 3: unbought wishes are not drawn; the next one's spot gets a soft white ring (DrawSpotRing);
                // bought ones stand on a contact shadow
                bool next = !bought && kv.Value == Progress.NextWish(room);
                if (next && nextRing == null) DrawSpotRing(part);
                if (!bought) continue;
                string sid = part.Sprite;
                if (!Theme.Has(sid)) continue;
                if (bought)
                {
                    var se = new Dictionary<string, object>
                    {
                        { "id", "Shadow_" + part.Sprite }, { "type", "image" }, { "sprite", "shadow_round" }, { "parent", "bg.art" },
                        { "nx", (double)part.Nx }, { "ny", (double)part.Ny }, { "pivot", "mc" }, { "nw", (double)(part.Nw * 1.1f) },
                        { "h", 1.0 }, { "decor", true },
                    };
                    var sn = homeL.Add(se, homeL["bg"]);
                    var art = homeL.RectOf("bg.art");
                    sn.Rt.sizeDelta = new Vector2(sn.R.width, Mathf.Max(6f, part.Nw * art.width * 0.22f));
                    sn.Img.color = new Color(0.25f, 0.17f, 0.1f, 0.42f);
                    sn.Rt.name = "ContactShadow";
                    placeItems.Add(sn);
                }
                var e = new Dictionary<string, object>
                {
                    { "id", "Wish_" + R.items[kv.Value].id + "_" + sid }, { "type", "image" }, { "sprite", sid }, { "parent", "bg.art" },
                    { "nx", (double)part.Nx }, { "ny", (double)part.Ny }, { "pivot", "bc" }, { "nw", (double)part.Nw }, { "decor", true },
                };
                var n = homeL.Add(e, homeL["bg"]);
                n.Rt.name = "Wish_" + R.items[kv.Value].id;
                placeItems.Add(n);
                if (kv.Value == justBought) DropIn(n.Rt, n.Img);
            }
        }

        /// <summary>Round 3: the next wish's spot. A soft white ring at 70%: a floor ellipse (56 x 20 pt) under big pieces, a
        /// small flat ellipse (28 x 11 pt) for things that stand on furniture, a round 28 pt ring for things on the wall. It
        /// pulses gently (Update) and opens the buy card / Wish List like the tag.</summary>
        void DrawSpotRing(Theme.PlacePart part)
        {
            var art = homeL.RectOf("bg.art");
            if (art.width <= 0) return;
            float bx = art.x + part.Nx * art.width, by = art.y + part.Ny * art.height, ih = part.Nh * art.height;
            bool wall = part.Ny < 0.3f;
            bool floor = !wall && ih >= 110f;
            float w = wall ? 28f : floor ? 64f : 36f, h = wall ? 28f : floor ? 24f : 13f;
            nextRingWall = wall;
            // a wall or overhead piece (string lights): the ring hangs just under the piece's lowest point, so the tag
            // can sit right under it, pointer up
            float cy = wall ? by + h / 2f + 4f : by - h * 0.3f;
            // a spot hidden behind the Level button or the launcher (the compact profile crops the floor): no ring; the
            // tag still points that way
            if (cy + h / 2f > homeL["level_btn"].R.y - 4f) { nextRingRect = new Rect(bx - w / 2f, cy - h / 2f, w, h); return; }
            // round 5: a wall / overhead wish with no surface under it (the string lights) gets no ring; the tag alone
            // points up at the piece's lowest point
            if (wall) { nextRingRect = new Rect(bx - 1f, by - 1f, 2f, 2f); return; }
            var root = Ui.Rect("WishRing", homeL.Root);
            Ui.PlaceCentre(root, bx, cy, w, h);
            // round 4: white at 90% with a 1.5 pt soft dark edge (navy 25%) so it reads on floor and wall alike
            var edge = Ui.Image("Edge", root, Art.SoftRing, Theme.C("navy", 0.25f));
            Ui.PlaceCentre(edge.rectTransform, w / 2f, h / 2f, w + 3f, h + 3f);
            var img = Ui.Image("Ring", root, Art.SoftRing, new Color(1, 1, 1, 0.9f));
            Ui.Stretch(img.rectTransform);
            var hit = Ui.Image("Hit", root, Art.White, new Color(1, 1, 1, 0), true);
            // 60 x 48 pt so the target stays >= 44 pt at the bottom of the 0.95 pulse
            Ui.PlaceCentre(hit.rectTransform, w / 2f, h / 2f, Mathf.Max(60f, w), 48f);
            var b = root.gameObject.AddComponent<UiButton>();
            b.Bg = img;
            b.OnClick = TagTap;
            nextRing = root;
            nextRingRect = new Rect(bx - w / 2f, cy - h / 2f, w, h);
            // above the room's wishes, under the tag
            root.SetSiblingIndex(homeL.Rt("wish_tag").GetSiblingIndex());
        }

        void RefreshPlaceItems() { if (drawnRoom > 0) DrawPlace(drawnRoom, -1); }

        /// <summary>Bought: the wish drops into its spot with a squash (G.4 / F.18); Reduce motion: it fades in.</summary>
        void DropIn(RectTransform rt, Image img)
        {
            if (img == null) return;
            Vector2 p0 = rt.anchoredPosition;
            img.color = new Color(1, 1, 1, 0);
            if (Motion.Reduce) { Tween.Run(0.3f, k => { if (img != null) img.color = new Color(1, 1, 1, k); }, null, img); return; }
            Tween.Run(0.5f, k =>
            {
                if (rt == null) return;
                img.color = new Color(1, 1, 1, Mathf.Clamp01(k * 3f));
                float fall = k < 0.6f ? 1f - Ui.EaseInQuad(k / 0.6f) : 0f;
                rt.anchoredPosition = p0 + new Vector2(0, 60f * fall);
                float sq = k > 0.6f ? Mathf.Sin((k - 0.6f) / 0.4f * Mathf.PI) * 0.08f : 0f;
                rt.localScale = new Vector3(1f + sq, 1f - sq, 1f);
            }, () => { if (rt != null) { rt.anchoredPosition = p0; rt.localScale = Vector3.one; img.color = Color.white; } }, img);
        }

        // ================================================================== first-purchase coach (D.2 1:25)

        void ShowHomeCoach()
        {
            homeCoachOn = true;
            homeCoach.gameObject.SetActive(true);
            homeCoach.SetAsLastSibling();
            var t = homeL["wish_tag"].R;
            homeCoach.anchoredPosition = new Vector2(Mathf.Clamp(t.center.x, 140 + 8, ctx.W - 140 - 8), -(t.yMax + 8f));
            if (!Motion.Reduce) { var rt = homeCoach; Tween.Run(0.24f, k => rt.localScale = Vector3.one * Mathf.Lerp(0.9f, 1f, Ui.EaseOutBack(k, 1.4f)), () => rt.localScale = Vector3.one, rt); }
        }

        void HideHomeCoach() { homeCoachOn = false; homeCoach.gameObject.SetActive(false); }

        // ================================================================== buy card + wish list (E.3)

        void BuildWishList()
        {
            buyPop = MakePopup("Buy", "buy_wish", p => Wire(p.L, "buy", "BuyButton", DoBuy));
            wishPop = MakePopup("WishList", "wishlist", p =>
            {
                // templates for the three row kinds; rows are cloned per wish
                foreach (var id in new[] { "row1", "row2", "row3", "row4", "row5" }) p.L.Show(id, false);
                p.L.Patch("sheet", "sprite", "sheet_frame");
                p.L.Patch("sheet", "slice_scale", 0.87805);
                p.L.SetSprite("sheet", "sheet_frame");
                var close = p.L["close"];
                // place switcher: arrows beside the title when there are other places (the design shows one place)
                var prev = p.L.Add(new Dictionary<string, object> { { "id", "prev_place" }, { "type", "iconbutton" }, { "sprite", "icon_left" }, { "parent", "sheet.face" }, { "anchor", "tr" }, { "x", -124.0 }, { "y", 24.0 }, { "size", 40.0 }, { "hit", 44.0 } }, p.L["sheet"]);
                var next = p.L.Add(new Dictionary<string, object> { { "id", "next_place" }, { "type", "iconbutton" }, { "sprite", "icon_right" }, { "parent", "sheet.face" }, { "anchor", "tr" }, { "x", -76.0 }, { "y", 24.0 }, { "size", 40.0 }, { "hit", 44.0 } }, p.L["sheet"]);
                prev.Rt.name = "PrevPlace"; next.Rt.name = "NextPlace";
                prev.Button.OnClick = () => SwitchWishPlace(-1);
                next.Button.OnClick = () => SwitchWishPlace(1);
                close.Rt.SetAsLastSibling();
            });
        }

        void OpenWishList(int room)
        {
            wishRoom = Mathf.Clamp(room, 1, Mathf.Max(1, Campaign.RoomCount));
            RebuildWishList();
            ShowPopup(wishPop, true);
        }

        void SwitchWishPlace(int d)
        {
            int r = wishRoom + d;
            if (r < 1 || r > Campaign.RoomCount) return;
            wishRoom = r;
            RebuildWishList();
        }

        /// <summary>Rows (72 pt, 8 apart) cloned from the layout's three row kinds: bought (row1: dimmed, "Bought", PAID
        /// stamp), ready (row3: "Ready · $8" and the primary S "Buy · $8"; "Buy" on compact), saving (row4: bar and price).</summary>
        void RebuildWishList()
        {
            var L = wishPop.L;
            foreach (var n in wishRowNodes) L.Remove(n);
            wishRowNodes.Clear();
            var R = Campaign.Rooms[wishRoom - 1];
            bool open = Progress.RoomUnlocked(wishRoom);
            int bought = Progress.RoomBought(wishRoom);
            L.Text("title", Campaign.RoomName(wishRoom));
            L.Text("count", open ? bought + " of " + R.items.Length + " bought" : "Opens after level " + (Campaign.FirstLevelOfRoom(wishRoom) - 1));
            L.SetValue("place_bar", bought / (float)R.items.Length);
            L.Show("prev_place", wishRoom > 1);
            L.Show("next_place", wishRoom < Campaign.RoomCount);
            var order = new List<int>();
            for (int i = 0; i < R.items.Length; i++) order.Add(i);
            order.Sort((a, b) => R.items[a].price.CompareTo(R.items[b].price));
            float y = 130f;
            foreach (int i in order)
            {
                var it = R.items[i];
                bool done = Progress.Bought(wishRoom, it.id);
                bool afford = !done && open && Progress.CanBuy(wishRoom, it);
                string tpl = done ? "row1" : afford ? "row3" : "row4";
                var e = CloneRow(L[tpl].E0, it.id, y);
                var row = L.Add(e, L["sheet"]);
                row.Rt.name = "WishRow_" + it.id;
                wishRowNodes.Add(row);
                string thumb = WishThumb(wishRoom, i);
                L.SetSprite(it.id + "_thumb", thumb);
                // owner review: a warm cream plate with 12 pt corners behind each thumbnail
                var plate = L[it.id + "_tile"];
                if (plate != null && plate.Img != null) { plate.Img.sprite = Art.RoundRect; plate.Img.type = UnityEngine.UI.Image.Type.Sliced; plate.Img.pixelsPerUnitMultiplier = 13f / 12f; plate.Img.color = new Color(0.98f, 0.95f, 0.88f, done ? 0.7f : 1f); }
                L.Text(it.id + "_name", it.name);
                if (done)
                {
                    L.Text(it.id + "_state", "Bought");
                    L.SetSprite(it.id + "_check", "paid_stamp_flat");
                    var ck = L[it.id + "_check"];
                    ck.Img.preserveAspect = true;
                    L.Patch(it.id + "_check", "x", 0.0);
                    L.Patch(it.id + "_check", "w", 56.0);
                    L.Relayout();
                }
                else if (afford)
                {
                    L.Text(it.id + "_state", "Ready · " + Ui.Money(it.price));
                    var bn = L[it.id + "_buy"];
                    bn.Rt.name = "RowBuy_" + it.id;
                    L.Text(it.id + "_buy", ctx.Compact ? "Buy" : "Buy · " + Ui.Money(it.price));
                    int idx = i;
                    bn.Button.OnClick = () => OpenBuyCard(wishRoom, idx, false);
                }
                else
                {
                    L.SetValue(it.id + "_bar", open ? Progress.Savings / (float)Math.Max(1, it.price) : 0f);
                    L.Text(it.id + "_price", Ui.Money(it.price));
                }
                y += 80f;
            }
            if (bought == R.items.Length && wishRoom < Campaign.RoomCount)
            {
                var nb = L.Add(new Dictionary<string, object> { { "id", "next_place_row" }, { "type", "button" }, { "variant", "secondary" }, { "size", "M" }, { "label", "Next place: " + Campaign.RoomName(wishRoom + 1) }, { "parent", "sheet.face" }, { "anchor", "tc" }, { "y", (double)(y + 4f) }, { "insetx", new List<object> { 24.0, 24.0 } } }, L["sheet"]);
                nb.Rt.name = "NextPlaceRow";
                nb.Button.OnClick = () => SwitchWishPlace(1);
                wishRowNodes.Add(nb);
            }
            L.Rt("close").SetAsLastSibling();
        }

        /// <summary>Clone a template row with new ids (&lt;itemId&gt;_thumb etc.) at y.</summary>
        static Dictionary<string, object> CloneRow(Dictionary<string, object> tpl, string itemId, float y)
        {
            var e = Layout.Clone(tpl);
            string tid = (string)e["id"];
            e["id"] = "row_" + itemId;
            e["y"] = (double)y;
            e.Remove("hidden");
            if (e.ContainsKey("children"))
                foreach (var o in (List<object>)e["children"])
                {
                    var c = (Dictionary<string, object>)o;
                    string cid = (string)c["id"];
                    c["id"] = itemId + cid.Substring(tid.Length);
                    if (c.ContainsKey("parent")) c["parent"] = itemId + ((string)c["parent"]).Substring(tid.Length);
                }
            return e;
        }

        string WishThumb(int room, int index)
        {
            if (room < 1 || room > Campaign.RoomCount || index < 0) return null;
            var it = Campaign.Rooms[room - 1].items[index];
            string id = "wish_" + it.id;
            // a room piece that is a scene layer (the gen14 canoe) has its own thumbnail
            if (Theme.Has(id + "__thumb")) return id + "__thumb";
            return Theme.Has(id) ? id : "obj_bag";
        }

        void OpenBuyCard(int room, int idx, bool guided)
        {
            if (room < 1 || idx < 0) return;
            bool fromCoach = homeCoachOn;
            HideHomeCoach();
            if (guided && homeRoot.gameObject.activeSelf && !fromCoach && !buyPop.Open && !wishPop.Open && !Progress.CoachDone(Coach.FirstWish) && Progress.TotalBought() == 0 && screenName == "home" && !pendingGuide)
            {
                // the first purchase is guided: home opens with a coach note on the wish tag; tapping the tag opens the card
                pendingGuide = true;
                StartCoroutine(GuideFirstWish());
                return;
            }
            buyCardRoom = room;
            buyCardIndex = idx;
            buyGuided = guided;
            var it = Campaign.Rooms[room - 1].items[idx];
            bool afford = Progress.CanBuy(room, it);
            var L = buyPop.L;
            L.Text("tab_title", "Your wish");
            L.SetSprite("hero", WishThumb(room, idx));
            L.Text("name", it.name);
            L.Text("where", "For " + Campaign.RoomName(room));
            L.Text("have", afford ? "You have " + Ui.Money(Progress.Savings) : Ui.Money(Progress.Savings) + " of " + Ui.Money(it.price) + " · keep saving");
            L.Show("buy", afford);
            L.Text("buy", "Buy · " + Ui.Money(it.price));
            HidePopupNow(wishPop);
            ShowPopup(buyPop, true);
        }

        bool pendingGuide;

        IEnumerator GuideFirstWish()
        {
            yield return new WaitForSecondsRealtime(Motion.D(0.4f));
            pendingGuide = false;
            RefreshHome();
            ShowHomeCoach();
            Publish();
        }

        void DoBuy()
        {
            if (buyCardRoom < 1 || buyCardIndex < 0) return;
            var it = Campaign.Rooms[buyCardRoom - 1].items[buyCardIndex];
            long before = Progress.Savings;
            if (!Progress.Buy(buyCardRoom, it)) { Toast("Keep saving for that one.", 1.6f); return; }
            Purchases++;
            bool first = !Progress.CoachDone(Coach.FirstWish);
            Progress.SetCoach(Coach.FirstWish);
            HidePopupNow(buyPop);
            Sfx.Chime(2);
            Haptic("success");
            if (!homeRoot.gameObject.activeSelf || inGame) ShowHome(true);
            int room = buyCardRoom;
            int idx = buyCardIndex;
            if (room != CurrentPlace()) homeL.Text("place_label", Campaign.RoomName(room));
            SetPlaceBg(room);
            DrawPlace(room, idx);
            // savings pill counts down
            long after = Progress.Savings;
            if (!Motion.Reduce) Tween.Run(0.6f, k => homeL.Text("savings_amount", Ui.Tab(Ui.Money((long)Mathf.Lerp(before, after, Ui.EaseOutCubic(k))))), () => homeL.Text("savings_amount", Ui.Tab(Ui.Money(after))), "savings");
            else homeL.Text("savings_amount", Ui.Tab(Ui.Money(after)));
            Confetti(new Vector2(ctx.W / 2f, ctx.H * 0.4f), 16);
            Toast("Bought: " + it.name + ".", 2f);
            StartCoroutine(AfterBuy(first, room, idx));
            Publish();
        }

        IEnumerator AfterBuy(bool first, int room, int idx)
        {
            yield return new WaitForSecondsRealtime(0.7f);
            RefreshHome();
            if (room != CurrentPlace()) { homeL.SetSprite("bg", PlaceBg(room)); DrawPlace(room, -1); }
            if (Progress.RoomBought(room) == Campaign.Rooms[room - 1].items.Length) Toast(Campaign.RoomName(room) + " is complete.", 2.2f);
            if (first && !Motion.Reduce)
            {
                // the Level button pulses once: the next step is to play
                var rt = homeL.Rt("level_btn");
                Tween.Run(0.5f, k => rt.localScale = Vector3.one * (1f + 0.08f * Mathf.Sin(k * Mathf.PI)), () => rt.localScale = Vector3.one, rt);
            }
        }

        // ================================================================== pause (E.8)

        UiToggle WireToggle(Layout l, string id, string objectName, Func<bool> get, Action<bool> set)
        {
            var n = l[id];
            n.Rt.name = objectName;
            var t = n.Toggle;
            t.Get = get;
            t.Set = set;
            toggles.Add(t);
            return t;
        }

        void BuildPause()
        {
            pausePop = MakePopup("Pause", "pause", p =>
            {
                WireToggle(p.L, "r1_toggle", "SoundToggle", () => Settings.Sound, v => { Settings.Sound = v; Sfx.Muted = !v; Settings.Save(); if (v) Sfx.Tick(3); });
                WireToggle(p.L, "r2_toggle", "MusicToggle", () => Settings.Music, v => { Settings.Music = v; Settings.Save(); });
                WireToggle(p.L, "r3_toggle", "VibrationToggle", () => Settings.Vibration, v => { Settings.Vibration = v; Settings.Save(); if (v) Haptic("light"); });
                Wire(p.L, "resume", "Resume", () => ShowPopup(pausePop, false));
                // owner review: Restart is the neutral (white) M button; rows 16 pt apart, 24 pt between groups
                p.L.Patch("r2", "y", 60.0); p.L.Patch("r3", "y", 120.0); p.L.Patch("rows", "h", 164.0);
                p.L.SetVariant("restart", "neutral");
                p.L.Patch("resume", "y", 264.0); p.L.Patch("restart", "y", 340.0); p.L.Patch("home", "y", 404.0); p.L.Patch("card", "h", 496.0);
                p.L.Relayout();
                Wire(p.L, "restart", "Restart", () =>
                    Confirm("Restart?", mode == Mode.Level ? "This try’s moves will be lost." : "This run’s savings will be lost.", "Restart", () => { HidePopupNow(pausePop); Restart(); }));
                Wire(p.L, "home", "PauseHome", () =>
                {
                    bool moved = State != null && State.MovesPlayed > 0;
                    if (!moved) { HidePopupNow(pausePop); ShowHome(true); return; }
                    Confirm("Leave?", mode == Mode.Level ? "This try’s moves will be lost." : "This run ends here.", "Home", () => { HidePopupNow(pausePop); ShowHome(true); });
                });
            });
        }

        void OpenPause()
        {
            if (!inGame || runOver || winSeq) return;
            board.CancelChain();
            pausePop.L.Text("subtitle", mode == Mode.Level ? LevelTitle() + " · " + Campaign.RoomName(dailyRun ? CurrentPlace() : levelDef.Room) : ModeName(mode));
            foreach (var t in toggles) t.Refresh(false);
            ShowPopup(pausePop, true);
        }

        // ================================================================== settings (E.8, from the home gear)

        int versionTaps;
        float versionTapAt;

        void BuildSettings()
        {
            settingsPop = MakePopup("Settings", "settings", p =>
            {
                WireToggle(p.L, "r1_toggle", "SoundSetting", () => Settings.Sound, v => { Settings.Sound = v; Sfx.Muted = !v; Settings.Save(); });
                WireToggle(p.L, "r2_toggle", "MusicSetting", () => Settings.Music, v => { Settings.Music = v; Settings.Save(); });
                WireToggle(p.L, "r3_toggle", "VibrationSetting", () => Settings.Vibration, v => { Settings.Vibration = v; Settings.Save(); });
                WireToggle(p.L, "r4_toggle", "MotionSetting", () => Settings.ReduceMotion, v => { Settings.ReduceMotion = v; Motion.Reduce = v; Settings.Save(); });
                var seg = p.L["seg"];
                seg.Rt.name = "FreePlayMoves";
                if (seg.Button != null) Destroy(seg.Button);
                var sc = seg.Rt.gameObject.AddComponent<UiSegmented>();
                sc.Node = seg; sc.A = p.L["seg_a"]; sc.B = p.L["seg_b"];
                sc.Get = () => Settings.Relaxed ? 1 : 0;
                sc.Set = v => { Settings.Relaxed = v == 1; Settings.Save(); };
                Wire(p.L, "howto", "HowToPlay", () => { HidePopupNow(settingsPop); StartPractice(); });
                Wire(p.L, "privacy", "Privacy", () => ShowInfo("Privacy", "CoinChain keeps your progress on this device only (browser storage). It collects no personal data, shows no ads and makes no network calls after loading."));
                Wire(p.L, "credits", "Credits", () => ShowInfo("Credits", "Game and code: the CoinChain team.\n\nTypeface: Nunito (Vernon Adams and contributors), SIL Open Font License 1.1.\n\nMade with Unity."));
                p.L.Text("version", "Version " + Version);
                Wire(p.L, "version", "VersionTap", () =>
                {
                    if (Time.unscaledTime - versionTapAt > 1.5f) versionTaps = 0;
                    versionTapAt = Time.unscaledTime;
                    if (++versionTaps >= 5) { versionTaps = 0; OpenLab(); }
                }).PressScale = 1f;
                var close = p.L["close"];
                if (close != null && close.Button != null) close.Button.OnClick = () => { ShowPopup(settingsPop, false); RefreshHome(); };
            });
        }

        void OpenSettings()
        {
            foreach (var t in toggles) t.Refresh(false);
            foreach (var s in settingsPop.Root.GetComponentsInChildren<UiSegmented>(true)) s.Refresh();
            ShowPopup(settingsPop, true);
        }
    }
}
