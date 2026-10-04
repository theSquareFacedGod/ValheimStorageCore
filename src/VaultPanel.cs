using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StorageCore
{
    /// <summary>
    /// The small window E opens on a Rune Vault: what it is, how full it is, its filter, and a "Drop all items"
    /// button (two clicks) so a vault can be emptied without a Storage Core, e.g. while rebuilding.
    /// </summary>
    internal static class VaultPanel
    {
        public static bool IsOpen { get; private set; }
        public static int ClosedFrame = -10;

        private const float W = 560f, H = 330f;
        private const float MaxDistance = 5f;

        private static GameObject _root;
        private static Text _title, _info, _status, _dropLabel;
        private static Container _vault;
        private static ZNetView _nview; // cached: the close check runs every frame
        private static int _openedFrame;
        private static float _nextRefresh;
        private static float _confirmUntil;
        private static string _theme;

        public static void Open(Container vault)
        {
            if (vault == null) return;
            if (StorageUI.IsOpen) StorageUI.Close();
            try
            {
                if (_root == null || _theme != ModConfig.UITheme.Value) Build();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Could not build the vault panel: {e}");
                return;
            }
            if (InventoryGui.instance != null && InventoryGui.IsVisible()) InventoryGui.instance.Hide();
            _vault = vault;
            _nview = Util.GetNView(vault);
            _openedFrame = Time.frameCount;
            _confirmUntil = 0f;
            _status.text = "";
            IsOpen = true;
            _root.SetActive(true);
            Refresh();
            if (Safety.Debug) Diagnostics.Log($"[Vault] Opened: tier {Vault.Tier(vault)}, {Vault.UsedSlots(vault)}/{Vault.TotalSlots(vault)} slots");
        }

        public static void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            ClosedFrame = Time.frameCount;
            _vault = null;
            _nview = null;
            if (_root) _root.SetActive(false);
            try { EventSystem.current?.SetSelectedGameObject(null); } catch { }
        }

        public static void Tick()
        {
            if (!IsOpen) return;
            var p = Player.m_localPlayer;
            if (p == null || p.IsDead() || _vault == null || _nview == null || !_nview.IsValid() ||
                Vector3.Distance(p.transform.position, _vault.transform.position) > MaxDistance)
            {
                Close();
                return;
            }
            if (Time.frameCount > _openedFrame + 1 &&
                (KeyInput.GetKeyDown(KeyCode.Escape) || KeyInput.GetKeyDown(KeyCode.Tab) || UseKeyDown()))
            {
                Close();
                return;
            }
            if (_confirmUntil > 0f && Time.time > _confirmUntil)
            {
                _confirmUntil = 0f;
                _dropLabel.text = "Drop all items";
            }
            if (Time.time >= _nextRefresh) Refresh();
        }

        private static bool UseKeyDown()
        {
            InputBlock.Bypass = true;
            try { return ZInput.GetButtonDown("Use"); }
            catch { return false; }
            finally { InputBlock.Bypass = false; }
        }

        private static void Refresh()
        {
            _nextRefresh = Time.time + 0.5f;
            if (_vault == null) return;
            int used = Vault.UsedSlots(_vault), total = Vault.TotalSlots(_vault);
            int items = 0;
            foreach (var it in _vault.GetInventory().GetAllItems()) items += it.m_stack;
            var filter = ChestFilter.Get(_vault);
            string filterText = filter == null ? "none (accepts anything)" : ChestFilter.Describe(filter, 6);
            bool core = Registry.IsInAnyCoreRange(_vault.transform.position);
            bool excluded = Registry.IsExcluded(_vault);
            _title.text = $"{VaultPiece.DisplayName}  <size=20><color=#{ColorUtility.ToHtmlStringRGB(UIFactory.TextDim)}>Tier {Vault.Tier(_vault)}</color></size>";
            _info.text =
                $"Slots: <b>{used} / {total}</b>   ({items} items)\n" +
                $"Filter: {filterText}\n" +
                (excluded ? "<color=#ff8080>Disconnected from the Storage Core (K on the vault)</color>\n"
                          : core ? "Connected to a Storage Core: take and store items in the core window.\n"
                                 : "<color=#ff9a6a>No Storage Core in range - build one within its radius to use this vault.</color>\n") +
                $"Next: {VaultTiers.NextText(_vault)}\n" +
                $"<color=#{ColorUtility.ToHtmlStringRGB(UIFactory.TextDim)}>Only removable when empty; gives back everything paid.</color>";
        }

        private static void OnUpgrade()
        {
            if (_vault == null) return;
            var vault = _vault;
            VaultTiers.TryUpgrade(vault, msg => { SetStatus(msg); _nextRefresh = 0f; });
        }

        private static void OnDrop()
        {
            if (_vault == null) return;
            if (_vault.GetInventory().NrOfItems() == 0)
            {
                SetStatus("The vault is already empty");
                return;
            }
            if (_confirmUntil <= 0f || Time.time > _confirmUntil)
            {
                int items = 0;
                foreach (var it in _vault.GetInventory().GetAllItems()) items += it.m_stack;
                _confirmUntil = Time.time + 4f;
                _dropLabel.text = $"Click again to drop {items} items";
                return;
            }
            _confirmUntil = 0f;
            _dropLabel.text = "Drop all items";
            var vault = _vault;
            Vault.DropAll(vault, msg => { SetStatus(msg); _nextRefresh = 0f; });
        }

        private static void SetStatus(string s)
        {
            if (_status != null) _status.text = s;
            if (Safety.Debug) Diagnostics.Log("[Vault] " + s);
        }

        private static void Build()
        {
            if (_root != null) UnityEngine.Object.Destroy(_root);
            _theme = ModConfig.UITheme.Value;
            UIFactory.ApplyTheme(_theme);
            _root = new GameObject("StorageCore_VaultPanel");
            UnityEngine.Object.DontDestroyOnLoad(_root);
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5000;
            var scaler = _root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            _root.AddComponent<GraphicRaycaster>();

            var panelImg = UIFactory.Image(_root.transform, "Panel", UIFactory.PanelBg);
            var panel = panelImg.rectTransform;
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(W, H);
            panel.anchoredPosition = Vector2.zero;
            float s = Mathf.Clamp(ModConfig.UIScale.Value, 0.5f, 2f);
            panel.localScale = new Vector3(s, s, 1f);
            var outline = panelImg.gameObject.AddComponent<Outline>();
            outline.effectColor = UIFactory.Border;
            outline.effectDistance = new Vector2(2, -2);

            _title = UIFactory.Label(panel, "Title", VaultPiece.DisplayName, 28, TextAnchor.MiddleLeft, UIFactory.Accent);
            _title.rectTransform.TopLeft(20, 10, W - 90, 44);
            var close = UIFactory.Button(panel, "Close", "X", 22, Close, out _);
            ((RectTransform)close.transform).TopLeft(W - 56, 12, 40, 40);

            var inner = UIFactory.Image(panel, "Inner", UIFactory.PanelInner);
            inner.rectTransform.TopLeft(16, 62, W - 32, 150);
            _info = UIFactory.Label(inner.transform, "Info", "", 18, TextAnchor.UpperLeft, UIFactory.TextColor);
            _info.rectTransform.Fill(12);

            var upgrade = UIFactory.Button(panel, "Upgrade", "Upgrade", 19, OnUpgrade, out _);
            ((RectTransform)upgrade.transform).TopLeft(16, 226, 170, 44);
            var drop = UIFactory.Button(panel, "DropAll", "Drop all items", 19, OnDrop, out _dropLabel);
            ((RectTransform)drop.transform).TopLeft(196, 226, 220, 44);
            var closeBtn = UIFactory.Button(panel, "CloseBottom", "Close", 19, Close, out _);
            ((RectTransform)closeBtn.transform).TopLeft(W - 136, 226, 120, 44);

            _status = UIFactory.Label(panel, "Status", "", 16, TextAnchor.MiddleLeft, UIFactory.TextDim);
            _status.rectTransform.TopLeft(20, 280, W - 40, 36);

            _root.SetActive(false);
        }

        public static void DestroyUI()
        {
            if (_root) UnityEngine.Object.Destroy(_root);
            _root = null;
            IsOpen = false;
        }
    }
}
