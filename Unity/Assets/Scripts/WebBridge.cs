using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CoinChain.Game
{
    /// <summary>Browser glue (clipboard, state snapshot for automated checks, URL parameters). No-ops outside WebGL.</summary>
    public static class WebBridge
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void CC_CopyText(string text);
        [DllImport("__Internal")] static extern void CC_Publish(string json);
        [DllImport("__Internal")] static extern void CC_Vibrate(string pattern);
        [DllImport("__Internal")] static extern float CC_DevicePixelRatio();
        [DllImport("__Internal")] static extern string CC_SafeInsets();
#endif

        /// <summary>window.devicePixelRatio (capped at 3, as the page passes it to Unity); 1 outside WebGL.</summary>
        public static float DevicePixelRatio()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            try { return CC_DevicePixelRatio(); } catch (Exception) { }
#endif
            return Mathf.Max(1f, Screen.dpi / 160f);
        }

        /// <summary>Safe-area insets in CSS px (top, right, bottom, left) from env(safe-area-inset-*); zeros outside WebGL.</summary>
        public static float[] SafeInsets()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                string s = CC_SafeInsets();
                if (!string.IsNullOrEmpty(s))
                {
                    var p = s.Split(',');
                    var r = new float[4];
                    for (int i = 0; i < 4 && i < p.Length; i++) float.TryParse(p[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r[i]);
                    return r;
                }
            }
            catch (Exception) { }
#endif
            return new float[4];
        }

        /// <summary>Haptic pulse via the Vibration API where the browser supports it (ms pattern). Counted in window.__ccVibrations.</summary>
        public static void Vibrate(int[] pattern)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            try { CC_Vibrate(string.Join(",", pattern)); } catch (Exception) { }
#endif
        }

        public static void Copy(string text)
        {
            GUIUtility.systemCopyBuffer = text;
#if UNITY_WEBGL && !UNITY_EDITOR
            try { CC_CopyText(text); } catch (Exception e) { Debug.LogWarning("clipboard: " + e.Message); }
#endif
        }

        /// <summary>Exposes a JSON snapshot as window.__coinchain (used by the headless-browser check to find coins).</summary>
        public static void Publish(string json)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            try { CC_Publish(json); } catch (Exception) { }
#endif
        }

        static Dictionary<string, string> query;

        /// <summary>Query-string parameter from the page URL (?autostart=endless&amp;demo=1&amp;seed=7), or null.</summary>
        public static string Param(string key)
        {
            if (query == null)
            {
                query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string url = Application.absoluteURL ?? "";
                int q = url.IndexOf('?');
                if (q >= 0)
                {
                    string qs = url.Substring(q + 1);
                    int hash = qs.IndexOf('#');
                    if (hash >= 0) qs = qs.Substring(0, hash);
                    foreach (var part in qs.Split('&'))
                    {
                        if (part.Length == 0) continue;
                        int eq = part.IndexOf('=');
                        string k = Uri.UnescapeDataString(eq >= 0 ? part.Substring(0, eq) : part);
                        string v = eq >= 0 ? Uri.UnescapeDataString(part.Substring(eq + 1)) : "1";
                        query[k] = v;
                    }
                }
            }
            string r;
            return query.TryGetValue(key, out r) ? r : null;
        }
    }
}
