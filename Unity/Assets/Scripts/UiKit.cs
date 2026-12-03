using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CoinChain.Game
{
    /// <summary>Toggle (F.12): the kit's toggle_on / toggle_off sprites (80 x 32, hit 44); the change cross-fades in 160 ms
    /// ease-out. Object names: "&lt;id&gt;" / "On" / "Off" / "Hit".</summary>
    public sealed class UiToggle : MonoBehaviour, IPointerClickHandler
    {
        public Image On, Off;
        public Func<bool> Get;
        public Action<bool> Set;
        bool shown;

        public void SetVisual(bool on, bool animate)
        {
            shown = on;
            Tween.Kill(this);
            if (!animate)
            {
                On.color = new Color(1, 1, 1, on ? 1 : 0);
                Off.color = new Color(1, 1, 1, on ? 0 : 1);
                return;
            }
            float a0 = On.color.a, a1 = on ? 1f : 0f;
            Tween.Run(0.16f, k => { float a = Mathf.Lerp(a0, a1, Ui.EaseOutCubic(k)); On.color = new Color(1, 1, 1, a); Off.color = new Color(1, 1, 1, 1f - a); }, null, this);
        }

        public void Refresh(bool animate) { SetVisual(Get != null && Get(), animate); }

        public void OnPointerClick(PointerEventData e)
        {
            bool v = !(Get != null ? Get() : shown);
            Set?.Invoke(v);
            SetVisual(v, true);
        }
    }

    /// <summary>Segmented control (F.13): the kit sprite has the left segment selected (white, ink label); the right
    /// selection mirrors the sprite. The selected label is body_l ink, the other label_enamel (white, sky_ink outline).</summary>
    public sealed class UiSegmented : MonoBehaviour, IPointerClickHandler
    {
        public LNode Node, A, B;
        public Func<int> Get;
        public Action<int> Set;

        Image track, thumb;
        int shown = -1;

        /// <summary>Owner review: a white track with a blue rim (the kit's savings pill) and a rounded sky thumb inset 4 pt
        /// that slides under the selected label (160 ms); white label on the thumb, ink on the other side.</summary>
        public void Refresh()
        {
            int v = Get != null ? Get() : 0;
            var rt = Node.Rt;
            float w = Node.R.width, h = Node.R.height;
            if (track == null)
            {
                if (Node.Img != null) { Node.Img.color = new Color(1, 1, 1, 0); Node.Img.raycastTarget = true; }
                track = Ui.Image("Track", rt, Theme.S("savings_pill"));
                track.type = Image.Type.Sliced;
                thumb = Ui.Image("Thumb", rt, Art.RoundRect, Theme.C("sky"));
                thumb.type = Image.Type.Sliced;
                track.transform.SetSiblingIndex(0);
                thumb.transform.SetSiblingIndex(1);
            }
            var ti = Theme.I("savings_pill");
            if (ti != null) track.pixelsPerUnitMultiplier = ti.BodyH / (h * Theme.Scale);
            Ui.Place(track.rectTransform, 0, 0, w, h);
            float tw = w / 2f - 4f, th = h - 8f;
            thumb.pixelsPerUnitMultiplier = 13f / (th / 2f);
            float to = v == 0 ? 4f : w / 2f;
            var tr = thumb.rectTransform;
            if (shown < 0 || Motion.Reduce) Ui.Place(tr, to, 4f, tw, th);
            else
            {
                float from = tr.anchoredPosition.x;
                tr.sizeDelta = new Vector2(tw, th);
                Tween.Run(0.16f, k => tr.anchoredPosition = new Vector2(Mathf.Lerp(from, to, Ui.EaseOutCubic(k)), -4f), null, tr);
            }
            shown = v;
            Style(A, v == 0);
            Style(B, v == 1);
        }

        void Style(LNode n, bool selected)
        {
            if (n == null || n.Text == null) return;
            var st = Theme.Type("body_l", Layout.CurrentCompact);
            if (selected) { st.Color = Color.white; st.StrokeW = 1.5f; st.StrokeColor = Theme.C("sky_ink"); }
            TextKit.Apply(n.Text, st);
            // the label sits centred in its half
            var half = new Rect(Node.R.x + (n == A ? 4f : Node.R.width / 2f), Node.R.y + 4f, Node.R.width / 2f - 4f, Node.R.height - 8f);
            TextKit.Layout(n, half);
        }

        public void OnPointerClick(PointerEventData e)
        {
            Vector2 local;
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, e.position, e.pressEventCamera, out local);
            int v = local.x < 0 ? 0 : 1;
            Set?.Invoke(v);
            Refresh();
        }
    }

    /// <summary>UI materials: desaturation for locked launcher entries (tint mode "desat").</summary>
    public static class UiShaders
    {
        static readonly Dictionary<int, Material> desat = new Dictionary<int, Material>();

        public static Material Desat(float amount)
        {
            int key = Mathf.RoundToInt(amount * 100);
            Material m;
            if (desat.TryGetValue(key, out m)) return m;
            var sh = Shader.Find("CoinChain/UIDesat");
            if (sh == null) return null;
            m = new Material(sh) { name = "Desat" + key };
            m.SetFloat("_Desat", amount);
            desat[key] = m;
            return m;
        }
    }
}
