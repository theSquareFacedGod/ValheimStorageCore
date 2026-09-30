using System.Collections.Generic;
using UnityEngine;

namespace StorageCore
{
    /// <summary>Makes chests glow for a few seconds ("where is this item?"). Purely local and visual.</summary>
    internal static class Locator
    {
        private static readonly Dictionary<GameObject, float> Active = new Dictionary<GameObject, float>();
        private static readonly List<GameObject> Done = new List<GameObject>();

        public static void Highlight(IEnumerable<Container> chests, float seconds = 20f)
        {
            if (MaterialMan.instance == null) return;
            foreach (var c in chests)
            {
                if (c == null) continue;
                var go = c.GetComponentInParent<WearNTear>() ? c.GetComponentInParent<WearNTear>().gameObject : c.gameObject;
                Active[go] = Time.time + seconds;
            }
        }

        public static void Update()
        {
            if (Active.Count == 0 || MaterialMan.instance == null) return;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 6f);
            var color = Color.Lerp(new Color(1f, 0.75f, 0.2f), new Color(1f, 1f, 0.7f), pulse);
            Done.Clear();
            foreach (var kv in Active)
            {
                var go = kv.Key;
                if (go == null) { Done.Add(go); continue; }
                if (Time.time > kv.Value)
                {
                    MaterialMan.instance.ResetValue(go, ShaderProps._Color);
                    MaterialMan.instance.ResetValue(go, ShaderProps._EmissionColor);
                    Done.Add(go);
                    continue;
                }
                MaterialMan.instance.SetValue(go, ShaderProps._EmissionColor, color * (0.35f + 0.35f * pulse));
                MaterialMan.instance.SetValue(go, ShaderProps._Color, color);
            }
            foreach (var go in Done) Active.Remove(go);
        }
    }
}
