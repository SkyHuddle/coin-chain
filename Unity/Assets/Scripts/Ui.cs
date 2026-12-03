using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CoinChain.Game
{
    /// <summary>Code-only uGUI helpers. Coordinates are pt, y measured DOWN from the parent's top-left corner.</summary>
    public static class Ui
    {
        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        public static RectTransform Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        public static RectTransform PlaceCentre(RectTransform rt, float cx, float cy, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(cx, -cy);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        public static RectTransform Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            rt.pivot = new Vector2(0, 1);
            return rt;
        }

        public static Image Image(string name, Transform parent, Sprite sprite, Color? color = null, bool raycast = false)
        {
            var rt = Rect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color ?? Color.white;
            img.raycastTarget = raycast;
            if (sprite != null && sprite.border != Vector4.zero) img.type = UnityEngine.UI.Image.Type.Sliced;
            return img;
        }

        /// <summary>Sprite by id (body rect), centred at (cx, cy) with the given size in pt.</summary>
        public static Image Sprite(string name, Transform parent, string id, float cx, float cy, float w, float h)
        {
            var img = Image(name, parent, Theme.S(id));
            PlaceCentre(img.rectTransform, cx, cy, w, h);
            return img;
        }

        /// <summary>Tabular figures for changing numbers: fixed-advance digits (screens2 README: mspace).</summary>
        public static string Tab(string s)
        {
            var sb = new StringBuilder(s.Length * 2);
            bool inRun = false;
            foreach (char c in s)
            {
                bool d = c >= '0' && c <= '9';
                if (d && !inRun) { sb.Append("<mspace=").Append(DigitEm).Append("em>"); inRun = true; }
                if (!d && inRun) { sb.Append("</mspace>"); inRun = false; }
                sb.Append(c);
            }
            if (inRun) sb.Append("</mspace>");
            return sb.ToString();
        }

        /// <summary>Widest Nunito digit advance in em (set from the font at start-up).</summary>
        public static string DigitEm = "0.6";

        public static string Money(long cents, bool centsSign = false) { return CoinChain.Core.Economy.Money(cents, centsSign); }

        public static CanvasGroup Group(GameObject go)
        {
            var g = go.GetComponent<CanvasGroup>();
            return g != null ? g : go.AddComponent<CanvasGroup>();
        }

        public static float EaseOutCubic(float t) { t = Mathf.Clamp01(t); float u = 1f - t; return 1f - u * u * u; }
        public static float EaseInCubic(float t) { t = Mathf.Clamp01(t); return t * t * t; }
        public static float EaseInOutCubic(float t) { t = Mathf.Clamp01(t); return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) / 2f; }
        public static float EaseInQuad(float t) { t = Mathf.Clamp01(t); return t * t; }
        public static float EaseOutBack(float t, float s = 1.70158f) { t = Mathf.Clamp01(t) - 1f; return 1f + t * t * ((s + 1f) * t + s); }

        /// <summary>Fall with a small landing hop: accelerates to the target by 78% of the time, then a short bounce.</summary>
        public static float FallBounce(float t, out float hop)
        {
            t = Mathf.Clamp01(t);
            hop = 0f;
            const float land = 0.78f;
            if (t < land) return EaseInQuad(t / land);
            float k = (t - land) / (1f - land);
            hop = Mathf.Sin(k * Mathf.PI) * (1f - k * 0.4f);
            return 1f;
        }
    }

    /// <summary>Tiny tween runner (unscaled time). Motion.Reduce turns decorative motion into fades.</summary>
    public sealed class Tween : MonoBehaviour
    {
        sealed class T { public float Dur, Time, Delay; public Action<float> Step; public Action Done; public object Owner; }
        static Tween inst;
        readonly List<T> list = new List<T>();
        readonly List<T> adding = new List<T>();

        static Tween I
        {
            get
            {
                if (inst == null) inst = new GameObject("Tweens").AddComponent<Tween>();
                return inst;
            }
        }

        public static void Run(float dur, Action<float> step, Action done = null, object owner = null, float delay = 0f)
        {
            if (owner != null) Kill(owner);
            I.adding.Add(new T { Dur = Mathf.Max(0.0001f, dur), Step = step, Done = done, Owner = owner, Delay = delay });
        }

        public static bool Busy(object owner)
        {
            if (inst == null || owner == null) return false;
            foreach (var t in inst.list) if (t.Owner == owner) return true;
            foreach (var t in inst.adding) if (t.Owner == owner) return true;
            return false;
        }

        public static void Kill(object owner)
        {
            if (inst == null || owner == null) return;
            inst.list.RemoveAll(t => t.Owner == owner);
            inst.adding.RemoveAll(t => t.Owner == owner);
        }

        void Update()
        {
            if (adding.Count > 0) { list.AddRange(adding); adding.Clear(); }
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (i >= list.Count) continue;
                var t = list[i];
                var uo = t.Owner as UnityEngine.Object;
                if (t.Owner is UnityEngine.Object && uo == null) { list.RemoveAt(i); continue; }
                if (t.Delay > 0f) { t.Delay -= dt; continue; }
                t.Time += dt;
                float k = Mathf.Clamp01(t.Time / t.Dur);
                try { t.Step?.Invoke(k); } catch (Exception e) { Debug.LogException(e); list.Remove(t); continue; }
                if (k >= 1f)
                {
                    list.Remove(t);
                    try { t.Done?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
                }
            }
        }
    }

    public static class Motion
    {
        /// <summary>"Reduce motion" setting: fades only, no scale bounces, no shake (G.3).</summary>
        public static bool Reduce;
        public static float D(float seconds) { return Reduce ? seconds * 0.6f : seconds; }
    }

    /// <summary>
    /// Enamel button with the kit's idle / pressed / disabled sprites (F.1-F.5). Press: pressed sprite and scale to 0.94 (icon
    /// buttons 0.92) in 80 ms; release: back-out to 1 in 120 ms (G.4). Disabled: the disabled sprite with the label in
    /// disabled_ink and no outline (sprite buttons) or 40% opacity (icon buttons). Reduce motion: no scale.
    /// </summary>
    public sealed class UiButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler, IPointerExitHandler
    {
        public Image Bg;
        public Sprite Normal, Pressed, Disabled;
        public TextMeshProUGUI Label;
        public Theme.Style LabelStyle;
        public float PressScale = 0.94f, DisabledAlpha = 1f, LabelPressDy;
        public Action OnClick;
        public Func<bool> Gate;
        public int Clicks;
        bool interactable = true, down;
        Vector2 labelRest;
        CanvasGroup group;

        public bool Interactable
        {
            get { return interactable; }
            set
            {
                if (interactable == value) return;
                interactable = value;
                if (Bg != null && Normal != null) Bg.sprite = value ? Normal : (Disabled ?? Normal);
                if (Label != null && LabelStyle != null && Disabled != null)
                {
                    if (value) TextKit.Apply(Label, LabelStyle);
                    else { var st = LabelStyle.Clone(); st.Color = Theme.C("disabled_ink"); st.StrokeW = 0; TextKit.Apply(Label, st); }
                }
                if (DisabledAlpha < 1f)
                {
                    if (group == null) group = Ui.Group(gameObject);
                    group.alpha = value ? 1f : DisabledAlpha;
                }
                // disabled buttons carry no shadow (screens2 README)
                var sh = transform.Find("Shadow");
                if (sh != null && Disabled != null) sh.gameObject.SetActive(value);
            }
        }

        public void OnPointerDown(PointerEventData e)
        {
            if (!interactable) return;
            down = true;
            if (Bg != null && Pressed != null) Bg.sprite = Pressed;
            if (Label != null && LabelPressDy != 0f) { labelRest = Label.rectTransform.anchoredPosition; Label.rectTransform.anchoredPosition = labelRest + new Vector2(0, -LabelPressDy); }
            if (Motion.Reduce || PressScale >= 1f) return;
            var tr = transform;
            float s0 = tr.localScale.x;
            Tween.Run(0.08f, k => tr.localScale = Vector3.one * Mathf.Lerp(s0, PressScale, Ui.EaseOutCubic(k)), null, this);
        }

        public void OnPointerUp(PointerEventData e) { if (down) Release(); }

        public void OnPointerExit(PointerEventData e) { if (down && !Application.isMobilePlatform) Release(); }

        void Release()
        {
            down = false;
            if (Bg != null && Normal != null) Bg.sprite = interactable ? Normal : (Disabled ?? Normal);
            if (Label != null && LabelPressDy != 0f) Label.rectTransform.anchoredPosition = labelRest;
            var tr = transform;
            if (Motion.Reduce || PressScale >= 1f) { tr.localScale = Vector3.one; return; }
            float s0 = tr.localScale.x;
            Tween.Run(0.12f, k => tr.localScale = Vector3.one * Mathf.LerpUnclamped(s0, 1f, Ui.EaseOutBack(k, 1.4f)), () => tr.localScale = Vector3.one, this);
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (!interactable) return;
            if (Gate != null && !Gate()) return;
            Clicks++;
            OnClick?.Invoke();
        }
    }
}
