using System;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StorageCore
{
    /// <summary>Small helpers to build uGUI in code (no asset bundles needed).</summary>
    internal static class UIFactory
    {
        // Colours of the current theme (set by ApplyTheme before the window is built).
        public static Color PanelBg, PanelInner, CellBg, CellHover, Accent, ButtonBg, ButtonActive, TextColor, TextDim;
        public static Color Border, Dark, KeyColor, Handle, HotbarCell;
        public static readonly Color KeepColor = new Color(0.35f, 0.85f, 0.40f, 1f);

        /// <summary>Scroll speed of the lists (copied from Valheim's own inventory scroll views when the window is built).</summary>
        public static float ScrollSensitivity = 120f;

        public static readonly string[] ThemeNames = { "Valheim", "Dark stone", "Frost", "Ember", "Mistlands" };

        static UIFactory() { ApplyTheme(ThemeNames[0]); }

        public static int ThemeIndex(string name)
        {
            for (int i = 0; i < ThemeNames.Length; i++)
                if (string.Equals(ThemeNames[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return 0;
        }

        private static Color C(float r, float g, float b, float a = 1f) => new Color(r, g, b, a);

        public static void ApplyTheme(string name)
        {
            switch (ThemeIndex(name))
            {
                case 1: // Dark stone
                    PanelBg = C(0.07f, 0.07f, 0.08f, 0.97f); PanelInner = C(0.12f, 0.12f, 0.13f, 0.95f);
                    CellBg = C(0.18f, 0.18f, 0.20f, 0.95f); CellHover = C(0.30f, 0.30f, 0.34f);
                    ButtonBg = C(0.23f, 0.23f, 0.26f); ButtonActive = C(0.38f, 0.40f, 0.47f);
                    TextColor = C(0.90f, 0.90f, 0.92f); TextDim = C(0.60f, 0.61f, 0.65f); Accent = C(0.60f, 0.85f, 1f);
                    Border = C(0.42f, 0.43f, 0.48f, 0.9f); Dark = C(0.04f, 0.04f, 0.05f, 0.97f);
                    KeyColor = C(0.80f, 0.85f, 0.95f); Handle = C(0.50f, 0.51f, 0.56f, 0.9f); HotbarCell = C(0.16f, 0.17f, 0.22f, 0.95f);
                    break;
                case 2: // Frost
                    PanelBg = C(0.05f, 0.08f, 0.12f, 0.96f); PanelInner = C(0.09f, 0.14f, 0.20f, 0.95f);
                    CellBg = C(0.13f, 0.20f, 0.28f, 0.95f); CellHover = C(0.21f, 0.32f, 0.44f);
                    ButtonBg = C(0.16f, 0.26f, 0.36f); ButtonActive = C(0.24f, 0.44f, 0.60f);
                    TextColor = C(0.88f, 0.94f, 1f); TextDim = C(0.58f, 0.68f, 0.78f); Accent = C(0.65f, 0.92f, 1f);
                    Border = C(0.38f, 0.58f, 0.74f, 0.9f); Dark = C(0.03f, 0.05f, 0.08f, 0.97f);
                    KeyColor = C(0.70f, 0.90f, 1f); Handle = C(0.40f, 0.60f, 0.78f, 0.9f); HotbarCell = C(0.12f, 0.18f, 0.32f, 0.95f);
                    break;
                case 3: // Ember
                    PanelBg = C(0.11f, 0.05f, 0.035f, 0.96f); PanelInner = C(0.18f, 0.085f, 0.055f, 0.95f);
                    CellBg = C(0.25f, 0.12f, 0.075f, 0.95f); CellHover = C(0.42f, 0.20f, 0.10f);
                    ButtonBg = C(0.35f, 0.15f, 0.075f); ButtonActive = C(0.60f, 0.28f, 0.10f);
                    TextColor = C(1f, 0.90f, 0.80f); TextDim = C(0.75f, 0.60f, 0.50f); Accent = C(1f, 0.72f, 0.35f);
                    Border = C(0.70f, 0.40f, 0.20f, 0.9f); Dark = C(0.06f, 0.03f, 0.02f, 0.97f);
                    KeyColor = C(1f, 0.78f, 0.40f); Handle = C(0.70f, 0.42f, 0.25f, 0.9f); HotbarCell = C(0.30f, 0.12f, 0.12f, 0.95f);
                    break;
                case 4: // Mistlands
                    PanelBg = C(0.08f, 0.06f, 0.11f, 0.96f); PanelInner = C(0.13f, 0.10f, 0.18f, 0.95f);
                    CellBg = C(0.19f, 0.15f, 0.26f, 0.95f); CellHover = C(0.31f, 0.24f, 0.42f);
                    ButtonBg = C(0.25f, 0.19f, 0.34f); ButtonActive = C(0.42f, 0.30f, 0.58f);
                    TextColor = C(0.93f, 0.89f, 1f); TextDim = C(0.66f, 0.60f, 0.76f); Accent = C(0.80f, 0.65f, 1f);
                    Border = C(0.55f, 0.42f, 0.72f, 0.9f); Dark = C(0.05f, 0.04f, 0.07f, 0.97f);
                    KeyColor = C(0.90f, 0.78f, 1f); Handle = C(0.55f, 0.45f, 0.70f, 0.9f); HotbarCell = C(0.16f, 0.14f, 0.30f, 0.95f);
                    break;
                default: // Valheim (wood and leather, the original look)
                    PanelBg = C(0.10f, 0.085f, 0.07f, 0.96f); PanelInner = C(0.16f, 0.135f, 0.11f, 0.95f);
                    CellBg = C(0.22f, 0.19f, 0.15f, 0.95f); CellHover = C(0.36f, 0.30f, 0.22f);
                    ButtonBg = C(0.30f, 0.24f, 0.17f); ButtonActive = C(0.50f, 0.38f, 0.20f);
                    TextColor = C(0.93f, 0.88f, 0.78f); TextDim = C(0.65f, 0.60f, 0.52f); Accent = C(0.55f, 0.85f, 1f);
                    Border = C(0.55f, 0.42f, 0.25f, 0.9f); Dark = C(0.06f, 0.05f, 0.04f, 0.96f);
                    KeyColor = C(0.95f, 0.82f, 0.45f); Handle = C(0.6f, 0.5f, 0.35f, 0.9f); HotbarCell = C(0.20f, 0.20f, 0.24f, 0.95f);
                    break;
            }
        }

        private static Font _font;

        public static Font Font
        {
            get
            {
                if (_font != null) return _font;
                try
                {
                    var fonts = Resources.FindObjectsOfTypeAll<Font>();
                    _font = fonts.FirstOrDefault(f => f.name.IndexOf("AveriaSerifLibre-Bold", StringComparison.OrdinalIgnoreCase) >= 0)
                            ?? fonts.FirstOrDefault(f => f.name.IndexOf("Averia", StringComparison.OrdinalIgnoreCase) >= 0)
                            ?? fonts.FirstOrDefault(f => f.name.IndexOf("Norse", StringComparison.OrdinalIgnoreCase) >= 0);
                }
                catch { }
                if (_font == null) { try { _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { } }
                if (_font == null) { try { _font = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { } }
                if (_font == null) { try { _font = Font.CreateDynamicFontFromOSFont("Arial", 16); } catch { } }
                return _font;
            }
        }

        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5; // UI
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>Anchor a rect. Anchors are 0..1, offsets in pixels.</summary>
        public static RectTransform Place(this RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            return rt;
        }

        /// <summary>Fixed-size rect anchored at the top-left of its parent.</summary>
        public static RectTransform TopLeft(this RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        public static RectTransform Fill(this RectTransform rt, float pad = 0f)
            => rt.Place(Vector2.zero, Vector2.one, new Vector2(pad, pad), new Vector2(-pad, -pad));

        public static Image Image(Transform parent, string name, Color color)
        {
            var rt = Rect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            return img;
        }

        public static Text Label(Transform parent, string name, string text, int size, TextAnchor anchor, Color color)
        {
            var rt = Rect(name, parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.fontSize = size;
            t.alignment = anchor;
            t.color = color;
            t.text = text;
            t.supportRichText = true;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            var shadow = rt.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, 0.8f);
            shadow.effectDistance = new Vector2(1, -1);
            return t;
        }

        /// <summary>
        /// Keeps a one-line label (window titles) on one line: lowers the font size until the text fits the width.
        /// Translated titles are often much longer than "Storage Core".
        /// </summary>
        public static void FitOneLine(Text t, float width, int minSize)
        {
            if (t == null) return;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            while (t.fontSize > minSize && t.preferredWidth > width) t.fontSize--;
        }

        public static Button Button(Transform parent, string name, string text, int size, Action onClick, out Text label)
        {
            var img = Image(parent, name, ButtonBg);
            var outline = img.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, 0.6f);
            var btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.3f, 1.2f, 1.05f, 1f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.colorMultiplier = 1.3f;
            btn.colors = colors;
            btn.onClick.AddListener(() =>
            {
                try { onClick?.Invoke(); } catch (Exception e) { Plugin.Log.LogError(e); }
            });
            label = Label(img.transform, "Label", text, size, TextAnchor.MiddleCenter, TextColor);
            label.rectTransform.Fill(2);
            // Translated button texts are often longer than the English ones: shrink them instead of cutting them off.
            label.resizeTextForBestFit = true;
            label.resizeTextMaxSize = size;
            label.resizeTextMinSize = Mathf.Max(8, size - 7);
            return btn;
        }

        /// <summary>Scroll view with a content rect that grows with its children.</summary>
        public static RectTransform ScrollView(Transform parent, string name, out ScrollRect scroll)
        {
            var bg = Image(parent, name, PanelInner);
            scroll = bg.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = ScrollSensitivity;
            scroll.inertia = false;

            var viewport = Rect("Viewport", bg.transform).Fill(4);
            viewport.gameObject.AddComponent<RectMask2D>();
            var vpImg = viewport.gameObject.AddComponent<Image>();
            vpImg.color = new Color(0, 0, 0, 0.01f); // receives scroll events

            var content = Rect("Content", viewport);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0, 0);
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

            scroll.viewport = viewport;
            scroll.content = content;

            // Scrollbar
            var sbImg = Image(bg.transform, "Scrollbar", new Color(0, 0, 0, 0.35f));
            sbImg.rectTransform.Place(new Vector2(1, 0), new Vector2(1, 1), new Vector2(-10, 4), new Vector2(-3, -4));
            var sb = sbImg.gameObject.AddComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            var area = Rect("Sliding", sbImg.transform).Fill();
            var handle = Image(area, "Handle", Handle);
            handle.rectTransform.Fill();
            sb.handleRect = handle.rectTransform;
            sb.targetGraphic = handle;
            scroll.verticalScrollbar = sb;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return content;
        }
    }

    /// <summary>Pointer events for item cells (left/right click, hover).</summary>
    internal class UICell : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public Action<PointerEventData.InputButton> OnClick;
        public Action OnEnter;
        public Action OnExit;
        public Image Background;
        public Color Normal = UIFactory.CellBg;

        public void OnPointerClick(PointerEventData e)
        {
            try { OnClick?.Invoke(e.button); } catch (Exception ex) { Plugin.Log.LogError(ex); }
        }

        public void OnPointerEnter(PointerEventData e)
        {
            if (Background) Background.color = UIFactory.CellHover;
            try { OnEnter?.Invoke(); } catch { }
        }

        public void OnPointerExit(PointerEventData e)
        {
            if (Background) Background.color = Normal;
            try { OnExit?.Invoke(); } catch { }
        }

        public void SetNormal(Color c)
        {
            Normal = c;
            if (Background) Background.color = c;
        }
    }

    /// <summary>
    /// A tiny text box that reads typed characters through IMGUI events. This works no matter
    /// which Unity input backend the game uses.
    /// Because it is not a real Unity input field, Unity never switches the system input method (IME: Chinese Pinyin,
    /// Japanese, Korean ...) on for it by itself, so the box does it while it has focus (GitHub issue #1). Committed
    /// IME text arrives as normal IMGUI characters; the text still being composed is only shown, in a different colour.
    /// </summary>
    internal class SearchBox : MonoBehaviour, IPointerClickHandler
    {
        public Text Display;
        public string Placeholder = "Search...";
        public string Prefix = "";
        public string Value = "";
        public bool Focused;
        public bool DigitsOnly;
        public int MaxLength = 40;
        public Action<SearchBox> OnFocus;
        public Action<string> OnChanged;
        private float _blink;

        /// <summary>
        /// Frame in which a box last handled Enter/Esc/Tab. The window also reacts to Esc/Tab, but through the Input
        /// System, which can see the same key press one frame later than this box's IMGUI event; without this the box
        /// would lose focus first and the late Esc would then close the whole window.
        /// </summary>
        public static int KeyHandledFrame = -10;

        /// <summary>True if a box handled Enter/Esc/Tab in the last two frames, so that key press is already used up.</summary>
        public static bool KeyJustHandled => Time.frameCount - KeyHandledFrame <= 2;

        public void OnPointerClick(PointerEventData e)
        {
            Focused = true;
            try { OnFocus?.Invoke(this); } catch { }
            if (e.button == PointerEventData.InputButton.Right) SetValue("");
        }

        public void SetValue(string v)
        {
            if (v == Value) return;
            Value = v;
            try { OnChanged?.Invoke(Value); } catch (Exception e) { Plugin.Log.LogError(e); }
        }

        private void Update()
        {
            if (Display == null) return;
            UpdateIme();
            _blink += Time.unscaledDeltaTime;
            bool caret = Focused && ((int)(_blink * 2f) % 2 == 0);
            if (string.IsNullOrEmpty(Value) && !Focused)
                Display.text = $"<color=#8a7f6e>{Placeholder}</color>";
            else
            {
                string comp = Composition;
                Display.text = Prefix + Escape(Value)
                             + (comp.Length > 0 ? $"<color=#e8c170>{Escape(comp)}</color>" : "")
                             + (caret ? "|" : " ");
            }
        }

        private static string Escape(string s) => s.Replace("<", "‹").Replace(">", "›");

        private void OnGUI()
        {
            if (!Focused) return;
            var e = Event.current;
            if (e == null || e.type != EventType.KeyDown) return;

            // While the IME is composing (and in the frame right after it commits), Enter/Backspace/Escape belong to the
            // IME: Enter picks the characters, Backspace edits the composition. They must not close the box or delete text.
            bool imeBusy = ImeBusy;
            if (e.keyCode == KeyCode.Backspace)
            {
                if (!imeBusy && Value.Length > 0) SetValue(Value.Substring(0, Value.Length - 1));
                e.Use();
                return;
            }
            if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.Escape || e.keyCode == KeyCode.Tab)
            {
                KeyHandledFrame = Time.frameCount;
                if (Safety.Debug) Diagnostics.Log($"[UI] {e.keyCode} in {name} (frame {Time.frameCount}): {(imeBusy ? "given to the IME" : "box left")}");
                if (!imeBusy) Focused = false;
                e.Use();
                return;
            }
            char c = e.character;
            if (DigitsOnly && !char.IsDigit(c)) { if (c != '\0') e.Use(); return; }
            if (c != '\0' && !char.IsControl(c) && Value.Length < MaxLength)
            {
                SetValue(Value + c);
                if (Safety.Debug && c > 0x7f) Diagnostics.Log($"[UI] typed '{c}' (U+{(int)c:X4}) into {name}");
                e.Use();
            }
        }

        // ------------------------------------------------------------------ IME (input method) support
        private bool _imeOn;
        private int _lastComposingFrame = -10;
        private string _isComposition = "";
        private UnityEngine.InputSystem.Keyboard _imeKeyboard;
        private Action<UnityEngine.InputSystem.LowLevel.IMECompositionString> _onComposition;
        private static bool _legacyInputFailed;
        private static readonly Vector3[] Corners = new Vector3[4];
        private Canvas _canvas;

        /// <summary>
        /// True while the IME is composing text for this box, and for one frame after it commits. Keys pressed then
        /// (Enter, Backspace, Esc) belong to the IME, so neither the box nor the window may act on them.
        /// </summary>
        public bool ImeBusy => _imeOn && (Composition.Length > 0 || Time.frameCount - _lastComposingFrame <= 1);

        /// <summary>The text the IME is still composing (not yet part of Value). Empty when not composing.</summary>
        private string Composition
        {
            get
            {
                if (!_imeOn) return "";
                string s = _isComposition;
                if (string.IsNullOrEmpty(s) && !_legacyInputFailed)
                {
                    try { s = UnityEngine.Input.compositionString; }
                    catch { _legacyInputFailed = true; } // game runs on the new Input System only
                }
                if (string.IsNullOrEmpty(s)) return "";
                _lastComposingFrame = Time.frameCount;
                return s;
            }
        }

        /// <summary>Switches the IME on while the box has focus and off again when it loses it. Number boxes never use it.</summary>
        private void UpdateIme()
        {
            bool want = Focused && !DigitsOnly && isActiveAndEnabled;
            if (want != _imeOn) SetIme(want);
            if (_imeOn) PlaceImeWindow();
        }

        private void SetIme(bool on)
        {
            _imeOn = on;
            _isComposition = "";
            // New Input System (what Valheim uses): enable the IME on the keyboard and listen to the composition text.
            try
            {
                var kb = UnityEngine.InputSystem.Keyboard.current;
                if (on && kb != null)
                {
                    if (_onComposition == null) _onComposition = c => _isComposition = c.ToString() ?? "";
                    kb.SetIMEEnabled(true);
                    kb.onIMECompositionChange += _onComposition;
                    _imeKeyboard = kb;
                }
                else if (!on && _imeKeyboard != null)
                {
                    _imeKeyboard.onIMECompositionChange -= _onComposition;
                    _imeKeyboard.SetIMEEnabled(false);
                    _imeKeyboard = null;
                }
            }
            catch (Exception e) { Diagnostics.Error("IME (Input System)", e); }
            // Old input manager: also set it in case the game has it active (throws if only the new Input System is on).
            if (!_legacyInputFailed)
            {
                try { UnityEngine.Input.imeCompositionMode = on ? IMECompositionMode.On : IMECompositionMode.Auto; }
                catch { _legacyInputFailed = true; }
            }
            if (Safety.Debug) Diagnostics.Log($"[UI] IME {(on ? "on" : "off")} for {name}");
        }

        /// <summary>Puts the IME candidate window just below the box (screen pixels, origin top-left).</summary>
        private void PlaceImeWindow()
        {
            try
            {
                var rt = Display != null ? Display.rectTransform : transform as RectTransform;
                if (rt == null) return;
                rt.GetWorldCorners(Corners); // 0 = bottom-left
                if (_canvas == null) _canvas = rt.GetComponentInParent<Canvas>();
                Camera cam = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay ? _canvas.worldCamera : null;
                Vector2 p = RectTransformUtility.WorldToScreenPoint(cam, Corners[0]);
                var pos = new Vector2(p.x, Screen.height - p.y);
                if (_imeKeyboard != null) _imeKeyboard.SetIMECursorPosition(pos);
                if (!_legacyInputFailed)
                {
                    try { UnityEngine.Input.compositionCursorPos = pos; }
                    catch { _legacyInputFailed = true; }
                }
            }
            catch (Exception e) { Diagnostics.Error("IME position", e); }
        }

        private void OnDisable()
        {
            // Window closed or hidden: never leave the IME switched on for the game.
            if (_imeOn) SetIme(false);
        }

        private void OnDestroy()
        {
            if (_imeOn) SetIme(false);
        }
    }
}
