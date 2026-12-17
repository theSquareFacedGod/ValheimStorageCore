using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StorageCore
{
    /// <summary>The Storage Core window: storage tab, crafting tab and your inventory with keep markers.</summary>
    internal static class StorageUI
    {
        public static bool IsOpen { get; private set; }
        public static int ClosedFrame = -10;
        public static CoreBlock CurrentCore { get; private set; }

        private enum Tab { Storage, Crafting, Upgrade, Vaults }
        private enum SortMode { Name, Count, Type }
        internal enum Category { All, Materials, Smelter, Food, Weapons, Armor, Tools, Trophies, Misc }
        private static Category _category = Category.All;
        private static readonly Dictionary<Category, Image> CategoryButtons = new Dictionary<Category, Image>();
        private static RectTransform _tooltip;
        private static Text _tooltipText;

        private static StorageNetwork _net;
        private static bool _actionBusy;
        private static float _actionStarted;
        private static Tab _tab = Tab.Storage;
        private static SortMode _sort = SortMode.Name;
        private static bool _dirty;
        private static int _signature;
        private static float _nextSignatureCheck;
        private static float _nextNetworkRebuild;
        private static string _status = "";
        private static float _statusUntil;
        private static string _hover = "";
        private static int _hoverIndex = -1;

        // UI objects
        private static GameObject _root;
        private static Text _title, _info, _footer, _sortLabel, _stationsLabel;
        private static Button _tabStorage, _tabCrafting, _tabUpgrade, _tabVaults;
        private static GameObject _vaultView;
        private static RectTransform _vaultContent;
        private static ScrollRect _vaultScroll;
        private static Text _vaultsLabel;
        private static readonly List<CraftRowView> VaultRows = new List<CraftRowView>();
        private static List<Container> _vaults = new List<Container>();
        private static readonly string[] TierMaterial = { "Timber", "Bronze", "Iron", "Silver", "Black metal", "Eitr", "Flametal" };
        private static SearchBox _search, _amount;

        private static bool TypingFocused => (_search != null && _search.Focused) || (_amount != null && _amount.Focused);

        /// <summary>True while an input method (Chinese Pinyin ...) is composing in the search box: Esc then cancels the composition, not the box.</summary>
        private static bool ImeBusy => _search != null && _search.Focused && _search.ImeBusy;

        private static void Unfocus()
        {
            if (_search) _search.Focused = false;
            if (_amount) _amount.Focused = false;
        }

        /// <summary>Amount typed into the "Amount" box, or 0 when empty.</summary>
        private static int TypedAmount => _amount != null && int.TryParse(_amount.Value, out int n) && n > 0 ? n : 0;
        private static RectTransform _storageContent, _craftContent, _playerGrid;
        private static GameObject _storageView, _craftView;
        private static ScrollRect _storageScroll, _craftScroll;

        private static readonly List<ItemCellView> StorageCells = new List<ItemCellView>();
        private static readonly List<ItemCellView> PlayerCells = new List<ItemCellView>();
        private static readonly List<CraftRowView> CraftRows = new List<CraftRowView>();
        private static List<StorageEntry> _entries = new List<StorageEntry>();
        private static List<CraftOption> _options = new List<CraftOption>();

        private const float PanelW = 1300f, PanelH = 760f;
        private const float CellSize = 64f;
        private const float RightW = 460f;     // player inventory panel (15% bigger than 1.0)
        private const float PlayerCell = 54f;

        private static RectTransform _panel, _depositRT;
        private static GameObject _helpOverlay;
        private static Image _helpButton;
        private static Text _helpHint;
        private static float _bodyH;

        private static void ApplyScale()
        {
            if (_panel == null) return;
            float s = Mathf.Clamp(ModConfig.UIScale.Value, 0.5f, 2f);
            _panel.localScale = new Vector3(s, s, 1f);
        }

        private static void ChangeScale(float delta)
        {
            float s = Mathf.Clamp(Mathf.Round((ModConfig.UIScale.Value + delta) * 20f) / 20f, 0.5f, 2f);
            ModConfig.UIScale.Value = s; // saved to the config file automatically
            ApplyScale();
            SetStatus($"Window size {Mathf.RoundToInt(s * 100)}%");
        }

        // ------------------------------------------------------------------ public API
        public static void Open(CoreBlock core)
        {
            if (core == null) return;
            if (IsOpen) Close();
            try
            {
                if (_root == null) Build();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Could not build Storage Core UI: {e}");
                return;
            }

            if (InventoryGui.instance != null && InventoryGui.IsVisible()) InventoryGui.instance.Hide();

            CurrentCore = core;
            IsOpen = true;
            _root.SetActive(true);
            ApplyScale();
            RebuildNetwork();
            if (Safety.Debug)
            {
                var stations = CoreCrafting.StationsNear(core.transform.position).Values
                    .Select(s => $"{Util.Localize(s.m_name)} {s.GetLevel()}").OrderBy(s => s).ToArray();
                Diagnostics.Log($"[Core] Opened: {_net.All.Count} chests in {ConfigSync.CoreRadius:0} m ({_net.BusyCount} open by others), " +
                                $"stations: {(stations.Length > 0 ? string.Join(", ", stations) : "none")}");
            }
            SetStatus(_net.All.Count == 0 ? "No chests in range. Build some chests near the core." : "", 4f);
            SelectTab(_tab);
            UpdateSwatches();
            _dirty = true;
        }

        public static void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            ClosedFrame = Time.frameCount;
            CurrentCore = null;
            _actionBusy = false;
            if (_helpOverlay != null && _helpOverlay.activeSelf) ToggleHelp();
            Unfocus();
            HideTooltip();
            if (_root) _root.SetActive(false);
            try { EventSystem.current?.SetSelectedGameObject(null); } catch { }
        }

        public static void RefreshIfOpen()
        {
            if (IsOpen) _dirty = true;
        }

        public static void DestroyUI()
        {
            if (_root) UnityEngine.Object.Destroy(_root);
            _root = null;
            IsOpen = false;
            StorageCells.Clear();
            PlayerCells.Clear();
            CraftRows.Clear();
            VaultRows.Clear();
            CategoryButtons.Clear();
            AmountLabels.Clear();
            Swatches.Clear();
            _amountShift = false;
        }

        public static void Tick()
        {
            if (!IsOpen) return;
            var player = Player.m_localPlayer;
            if (player == null || player.IsDead() || CurrentCore == null || !CurrentCore.IsValid)
            {
                Close();
                return;
            }
            if (Vector3.Distance(player.transform.position, CurrentCore.transform.position) > ModConfig.UIAutoCloseDistance.Value)
            {
                Close();
                return;
            }

            if (KeyInput.GetKeyDown(KeyCode.Escape))
            {
                if (Safety.Debug) Diagnostics.Log($"[UI] Esc in window (frame {Time.frameCount}): typing={TypingFocused}, imeBusy={ImeBusy}, box used it={SearchBox.KeyJustHandled}");
                if (SearchBox.KeyJustHandled) { } // a text box already used this Esc (left the box or gave it to the IME)
                else if (TypingFocused) { if (!ImeBusy) Unfocus(); }
                else { Close(); return; }
            }
            if (!TypingFocused && !SearchBox.KeyJustHandled && KeyInput.GetKeyDown(KeyCode.Tab))
            {
                Close();
                return;
            }

            // The HUD's hover text can block clicks even when empty; make it click-through.
            try { if (Hud.instance != null && Hud.instance.m_hoverName != null) Hud.instance.m_hoverName.raycastTarget = false; } catch { }
            if (Safety.Debug) DebugClick();

            if (Time.time >= _nextNetworkRebuild) RebuildNetwork();

            if (Time.time >= _nextSignatureCheck)
            {
                _nextSignatureCheck = Time.time + 0.4f;
                int sig = ComputeSignature();
                if (sig != _signature) { _signature = sig; _dirty = true; }
            }

            if (_dirty)
            {
                _dirty = false;
                long t = Diagnostics.PerfStart();
                try { Refresh(); } catch (Exception e) { Plugin.Log.LogError(e); }
                Diagnostics.PerfEnd(t, $"Window refresh ({_tab} tab)", () => NetSize(_net));
            }

            UpdateAmountLabels();
            UpdateFooter();
        }

        private static readonly List<RaycastResult> DebugHits = new List<RaycastResult>();

        /// <summary>With LogEveryTransfer on, logs what is under the mouse on every click (UI debugging).</summary>
        private static void DebugClick()
        {
            try
            {
                var mouse = UnityEngine.InputSystem.Mouse.current;
                if (mouse == null || !mouse.leftButton.wasPressedThisFrame || EventSystem.current == null) return;
                var ev = new PointerEventData(EventSystem.current) { position = mouse.position.ReadValue() };
                DebugHits.Clear();
                EventSystem.current.RaycastAll(ev, DebugHits);
                var names = DebugHits.Take(5).Select(h => $"{h.gameObject.name} (canvas {h.module?.name}, order {h.sortingOrder})");
                Plugin.Log.LogInfo($"[UI] click at {ev.position}: " + string.Join(" > ", names.ToArray()));
            }
            catch (Exception e) { Diagnostics.Error("UI click log", e); }
        }

        // ------------------------------------------------------------------ network
        private static void RebuildNetwork()
        {
            _nextNetworkRebuild = Time.time + 2f;
            // The window only looks at the chests; nothing is claimed until items actually move (see Run).
            long t = Diagnostics.PerfStart();
            _net = StorageNetwork.ForCore(CurrentCore);
            _net.ViewAll = true;
            Diagnostics.PerfEnd(t, "Finding the chests of the core", () => $"{_net.All.Count} chests, {Registry.Containers.Count} chests loaded");
        }

        /// <summary>
        /// Runs an action that changes chests: claims the chests (from other players if needed), runs the action
        /// on the ones this client got, and releases them again after a short grace time. 'busy' is the number of
        /// chests that could not be claimed because someone else is using them right now.
        /// </summary>
        /// <param name="label">Name of the action for the slow-action warning in the log ("[Perf] Tidy chests took ...").</param>
        private static void Run(string label, IEnumerable<Container> chests, Action<StorageNetwork, int> action)
        {
            if (_net == null) return;
            if (_actionBusy && Time.time - _actionStarted < 5f)
            {
                SetStatus("One moment...", 1f);
                return;
            }
            var net = _net;
            var list = (chests ?? net.All).Where(c => c != null).Distinct().ToList();
            _actionBusy = true;
            _actionStarted = Time.time;
            Ownership.Use(list, () =>
            {
                _actionBusy = false;
                if (!IsOpen || Player.m_localPlayer == null) return;
                int busy = list.Count(c => c != null && (!Util.IsOwner(c) || c.IsInUse()));
                net.ViewAll = false;
                long t = Diagnostics.PerfStart();
                try { action(net, busy); }
                catch (Exception e) { Plugin.Log.LogError(e); }
                finally
                {
                    net.ViewAll = true;
                    Diagnostics.PerfEnd(t, label, () => NetSize(net));
                }
                VanillaCrafting.Invalidate();
                _dirty = true;
            });
        }

        /// <summary>"30 chests, 1200 stacks" for the slow-action warnings (only built when an action was slow).</summary>
        internal static string NetSize(StorageNetwork net)
        {
            if (net == null) return "no network";
            int stacks = 0;
            foreach (var c in net.All) if (c != null && c.GetInventory() != null) stacks += c.GetInventory().GetAllItems().Count;
            return $"{net.All.Count} chests, {stacks} stacks";
        }

        private static string BusyNote(int busy) =>
            busy <= 0 ? "" : $" <color=#ff9a6a>({busy} chest{(busy == 1 ? " is" : "s are")} in use by someone else right now)</color>";

        private static int ComputeSignature()
        {
            unchecked
            {
                int h = 17;
                foreach (var c in _net.Readable)
                {
                    h = h * 31 + c.GetInstanceID();
                    foreach (var it in c.GetInventory().GetAllItems())
                        h = h * 31 + it.m_shared.m_name.GetHashCode() * 7 + it.m_stack;
                }
                var p = Player.m_localPlayer;
                if (p != null)
                    foreach (var it in p.GetInventory().GetAllItems())
                        h = h * 31 + it.m_shared.m_name.GetHashCode() + it.m_stack * 13 + it.m_gridPos.x * 101 + it.m_gridPos.y * 1009 + (it.m_equipped ? 5 : 0);
                h = h * 31 + _net.BusyCount;
                return h;
            }
        }

        // ------------------------------------------------------------------ building the window
        private static void Build()
        {
            UIFactory.ApplyTheme(ModConfig.UITheme.Value);
            UIFactory.ScrollSensitivity = ScrollSpeed();
            _root = new GameObject("StorageCore_UI");
            UnityEngine.Object.DontDestroyOnLoad(_root);
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Must be above Valheim's HUD canvas: its (invisible) hover-text box sits right of the
            // screen centre and was swallowing clicks on the Deposit all button.
            canvas.sortingOrder = 5000;
            var scaler = _root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            _root.AddComponent<GraphicRaycaster>();

            if (EventSystem.current == null)
                Plugin.Log.LogWarning("No EventSystem found - UI clicks may not work");

            var panelImg = UIFactory.Image(_root.transform, "Panel", UIFactory.PanelBg);
            var panel = panelImg.rectTransform;
            _panel = panel;
            if (!_scaleHooked) { _scaleHooked = true; ModConfig.UIScale.SettingChanged += (_, __) => ApplyScale(); }
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(PanelW, PanelH);
            panel.anchoredPosition = Vector2.zero;
            var outline = panelImg.gameObject.AddComponent<Outline>();
            outline.effectColor = UIFactory.Border;
            outline.effectDistance = new Vector2(2, -2);

            // Header
            _title = UIFactory.Label(panel, "Title", CorePiece.DisplayName, 30, TextAnchor.MiddleLeft, UIFactory.Accent);
            _title.rectTransform.TopLeft(20, 10, 220, 44);
            BuildSwatches(panel, 240, 20);
            _info = UIFactory.Label(panel, "Info", "", 17, TextAnchor.MiddleRight, UIFactory.TextDim);
            _info.rectTransform.TopLeft(500, 10, PanelW - 500 - 302, 44);
            var theme = UIFactory.Button(panel, "Theme", "Theme", 17, CycleTheme, out _);
            ((RectTransform)theme.transform).TopLeft(PanelW - 282, 12, 80, 40);
            var helpBtn = UIFactory.Button(panel, "Help", "?", 24, ToggleHelp, out _);
            ((RectTransform)helpBtn.transform).TopLeft(PanelW - 196, 12, 40, 40);
            _helpButton = helpBtn.GetComponent<Image>();
            var smaller = UIFactory.Button(panel, "Smaller", "-", 24, () => ChangeScale(-0.05f), out _);
            ((RectTransform)smaller.transform).TopLeft(PanelW - 150, 12, 40, 40);
            var bigger = UIFactory.Button(panel, "Bigger", "+", 24, () => ChangeScale(0.05f), out _);
            ((RectTransform)bigger.transform).TopLeft(PanelW - 104, 12, 40, 40);
            var close = UIFactory.Button(panel, "Close", "X", 22, Close, out _);
            ((RectTransform)close.transform).TopLeft(PanelW - 56, 12, 40, 40);

            // Tabs + search + sort
            _tabStorage = UIFactory.Button(panel, "TabStorage", "Storage", 18, () => SelectTab(Tab.Storage), out _);
            ((RectTransform)_tabStorage.transform).TopLeft(20, 62, 96, 38);
            _tabCrafting = UIFactory.Button(panel, "TabCrafting", "Crafting", 18, () => SelectTab(Tab.Crafting), out _);
            ((RectTransform)_tabCrafting.transform).TopLeft(120, 62, 96, 38);
            _tabUpgrade = UIFactory.Button(panel, "TabUpgrade", "Upgrade", 18, () => SelectTab(Tab.Upgrade), out _);
            ((RectTransform)_tabUpgrade.transform).TopLeft(220, 62, 96, 38);
            _tabVaults = UIFactory.Button(panel, "TabVaults", "Vaults", 18, () => SelectTab(Tab.Vaults), out _);
            ((RectTransform)_tabVaults.transform).TopLeft(320, 62, 96, 38);

            _search = TextBox(panel, "Search", 424, 314, "Click to search...  (right-click clears)");
            _search.OnChanged = _ => { _dirty = true; ScrollTop(); };

            var sort = UIFactory.Button(panel, "Sort", "Sort: Name", 17, CycleSort, out _sortLabel);
            ((RectTransform)sort.transform).TopLeft(748, 62, 120, 38);

            AmountButton(panel, "-5", 878, -5);
            AmountButton(panel, "-1", 918, -1);
            _amount = TextBox(panel, "Amount", 958, 140, "Amount: stack");
            _amount.DigitsOnly = true;
            _amount.MaxLength = 5;
            _amount.Prefix = "Amount: ";
            _amount.OnChanged = _ => { if (_hoverIndex >= 0) OnStorageHover(_hoverIndex); };
            AmountButton(panel, "+1", 1102, 1);
            AmountButton(panel, "+5", 1142, 5);

            // Left: storage view
            float leftW = PanelW - 20 - 20 - RightW - 16;
            float bodyTop = 112, bodyH = PanelH - bodyTop - 50;
            _bodyH = bodyH;
            _storageContent = UIFactory.ScrollView(panel, "StorageView", out _storageScroll);
            _storageView = _storageScroll.gameObject;
            ((RectTransform)_storageView.transform).TopLeft(20, bodyTop + 38, leftW, bodyH - 38);
            var catRow = UIFactory.Rect("Categories", panel);
            catRow.TopLeft(20, bodyTop, leftW, 32);
            _categoryRow = catRow.gameObject;
            float cx = 0;
            foreach (Category cat in Enum.GetValues(typeof(Category)))
            {
                var c = cat;
                var b = UIFactory.Button(catRow, "Cat" + cat, cat.ToString(), 15, () => { _category = c; UpdateCategoryButtons(); _dirty = true; ScrollTop(); }, out _);
                ((RectTransform)b.transform).TopLeft(cx, 0, 70, 32);
                CategoryButtons[cat] = b.GetComponent<Image>();
                cx += 73;
            }
            var tidy = UIFactory.Button(catRow, "Tidy", "Tidy chests", 15, TidyChests, out _);
            ((RectTransform)tidy.transform).TopLeft(leftW - 112, 0, 112, 32);
            _tidyButton = tidy.gameObject;
            UpdateCategoryButtons();
            var grid = _storageContent.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(CellSize, CellSize);
            grid.spacing = new Vector2(5, 5);
            grid.padding = new RectOffset(6, 16, 6, 6);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = Mathf.Max(1, Mathf.FloorToInt((leftW - 30) / (CellSize + 5)));

            // Left: crafting view
            var craftHolder = UIFactory.Rect("CraftHolder", panel);
            craftHolder.TopLeft(20, bodyTop + 38, leftW, bodyH - 38); // below the category row
            _craftView = craftHolder.gameObject;
            _stationsLabel = UIFactory.Label(craftHolder, "Stations", "", 16, TextAnchor.MiddleLeft, UIFactory.TextDim);
            _stationsLabel.rectTransform.TopLeft(4, 0, leftW - 8, 26);
            _craftContent = UIFactory.ScrollView(craftHolder, "CraftList", out _craftScroll);
            ((RectTransform)_craftScroll.transform).TopLeft(0, 30, leftW, bodyH - 38 - 30);
            var vlg = _craftContent.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4;
            vlg.padding = new RectOffset(4, 16, 4, 4);
            vlg.childControlHeight = false;
            vlg.childControlWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childForceExpandWidth = true;

            // Left: Rune Vault list (no category row in this tab, so it starts higher)
            var vaultHolder = UIFactory.Rect("VaultHolder", panel);
            vaultHolder.TopLeft(20, bodyTop, leftW, bodyH);
            _vaultView = vaultHolder.gameObject;
            _vaultsLabel = UIFactory.Label(vaultHolder, "VaultInfo", "", 16, TextAnchor.MiddleLeft, UIFactory.TextDim);
            _vaultsLabel.rectTransform.TopLeft(4, 0, leftW - 210, 32);
            var moveIn = UIFactory.Button(vaultHolder, "MoveIntoVaults", "Move into vaults", 15, MoveIntoVaults, out _);
            ((RectTransform)moveIn.transform).TopLeft(leftW - 200, 0, 200, 32);
            _vaultContent = UIFactory.ScrollView(vaultHolder, "VaultList", out _vaultScroll);
            ((RectTransform)_vaultScroll.transform).TopLeft(0, 38, leftW, bodyH - 38);
            var vvlg = _vaultContent.gameObject.AddComponent<VerticalLayoutGroup>();
            vvlg.spacing = 4;
            vvlg.padding = new RectOffset(4, 16, 4, 4);
            vvlg.childControlHeight = false;
            vvlg.childControlWidth = true;
            vvlg.childForceExpandHeight = false;
            vvlg.childForceExpandWidth = true;
            _vaultView.SetActive(false);

            // Right: player inventory
            float rightX = 20 + leftW + 16;
            var right = UIFactory.Image(panel, "PlayerPanel", UIFactory.PanelInner).rectTransform;
            right.TopLeft(rightX, bodyTop, RightW, bodyH);
            var ptitle = UIFactory.Label(right, "Title", "Your inventory", 20, TextAnchor.MiddleLeft, UIFactory.TextColor);
            ptitle.rectTransform.TopLeft(12, 6, RightW - 24, 30);
            _playerGrid = UIFactory.Rect("Grid", right);
            _playerGrid.TopLeft(12, 42, RightW - 24, 4 * (PlayerCell + 2));

            // Action buttons live in their own row container that is always drawn (and hit-tested) last.
            _depositRT = UIFactory.Rect("Actions", right);
            _depositRT.TopLeft(12, 42 + 4 * (PlayerCell + 2) + 12, RightW - 24, 44);
            float bw = (RightW - 24 - 12) / 3f;
            var depositAll = UIFactory.Button(_depositRT, "DepositAll", "Deposit all", 17, DepositAll, out _);
            ((RectTransform)depositAll.transform).TopLeft(0, 0, bw, 44);
            var refill = UIFactory.Button(_depositRT, "Refill", "Refill", 17, Refill, out _);
            ((RectTransform)refill.transform).TopLeft(bw + 6, 0, bw, 44);
            var repair = UIFactory.Button(_depositRT, "RepairAll", "Repair all", 17, RepairAll, out _);
            ((RectTransform)repair.transform).TopLeft(2 * (bw + 6), 0, bw, 44);

            // Small hint under the buttons (hidden when a big inventory needs the room).
            _helpHint = UIFactory.Label(right, "HelpHint", "Press <color=#f2d173>?</color> at the top for all controls", 15, TextAnchor.MiddleCenter, UIFactory.TextDim);
            BuildHelpOverlay(panel, 20, bodyTop, PanelW - 40, bodyH); // covers the whole window body
            _depositRT.SetAsLastSibling();

            // Footer
            _footer = UIFactory.Label(panel, "Footer", "", 17, TextAnchor.MiddleLeft, UIFactory.TextColor);
            _footer.rectTransform.TopLeft(20, PanelH - 44, PanelW - 40, 36);

            var tipImg = UIFactory.Image(panel, "Tooltip", UIFactory.Dark);
            tipImg.raycastTarget = false;
            tipImg.gameObject.AddComponent<Outline>().effectColor = UIFactory.Border;
            _tooltip = tipImg.rectTransform;
            _tooltip.anchorMin = _tooltip.anchorMax = new Vector2(0, 1);
            _tooltip.pivot = new Vector2(0, 1);
            _tooltipText = UIFactory.Label(_tooltip, "Text", "", 15, TextAnchor.UpperLeft, UIFactory.TextColor);
            _tooltipText.rectTransform.Place(Vector2.zero, Vector2.one, new Vector2(10, 8), new Vector2(-10, -8));
            _tooltip.gameObject.SetActive(false);

            _root.SetActive(false);
        }

        private static GameObject _categoryRow, _tidyButton, _swatchRow;
        private static bool _scaleHooked;
        private static readonly List<KeyValuePair<Image, Color>> Swatches = new List<KeyValuePair<Image, Color>>();

        /// <summary>Colour swatches for the obelisk glow (only shown for obelisks).</summary>
        private static void BuildSwatches(Transform panel, float x, float y)
        {
            var row = UIFactory.Rect("Swatches", panel);
            row.TopLeft(x, y, 260, 26);
            _swatchRow = row.gameObject;
            for (int i = 0; i < ObeliskColor.Swatches.Length; i++)
            {
                var col = ObeliskColor.Swatches[i];
                var b = UIFactory.Button(row, "Swatch" + i, "", 10, () => PickColor(col), out _);
                var img = b.GetComponent<Image>();
                img.color = col;
                ((RectTransform)b.transform).TopLeft(i * 28, 0, 24, 24);
                Swatches.Add(new KeyValuePair<Image, Color>(img, col));
            }
        }

        private static void PickColor(Color c)
        {
            if (CurrentCore == null) return;
            if (ObeliskColor.Set(CurrentCore, c)) SetStatus("Obelisk colour changed (everyone sees it)");
            UpdateSwatches();
        }

        private static void UpdateSwatches()
        {
            if (_swatchRow == null) return;
            bool obelisk = CurrentCore != null && CurrentCore.GetComponent<ObeliskColor>() != null;
            _swatchRow.SetActive(obelisk);
            if (!obelisk) return;
            int current = ObeliskColor.Pack(ObeliskColor.Current(CurrentCore));
            foreach (var kv in Swatches)
            {
                if (kv.Key == null) continue;
                var o = kv.Key.GetComponent<Outline>();
                bool on = ObeliskColor.Pack(kv.Value) == current;
                if (o != null)
                {
                    o.effectColor = on ? Color.white : new Color(0, 0, 0, 0.6f);
                    o.effectDistance = on ? new Vector2(2, -2) : new Vector2(1, -1);
                }
            }
        }

        private static void CycleTheme()
        {
            int next = (UIFactory.ThemeIndex(ModConfig.UITheme.Value) + 1) % UIFactory.ThemeNames.Length;
            ModConfig.UITheme.Value = UIFactory.ThemeNames[next];
            var core = CurrentCore;
            var tab = _tab;
            Close();
            DestroyUI();
            _tab = tab;
            if (core != null) Open(core);
            SetStatus("Theme: " + UIFactory.ThemeNames[next]);
        }

        /// <summary>Same scroll speed as Valheim's own scroll lists (at least 3x the old speed), times the ScrollSpeed setting.</summary>
        private static float ScrollSpeed()
        {
            float valheim = 0f;
            try
            {
                if (InventoryGui.instance != null)
                    foreach (var sr in InventoryGui.instance.GetComponentsInChildren<ScrollRect>(true))
                        valheim = Mathf.Max(valheim, sr.scrollSensitivity);
            }
            catch { }
            float s = Mathf.Max(valheim, 120f) * Mathf.Clamp(ModConfig.ScrollSpeed.Value, 0.2f, 5f);
            if (Safety.Debug) Plugin.Log.LogInfo($"Scroll speed {s} (Valheim's lists: {valheim})");
            return s;
        }

        /// <summary>Category filter used by the storage grid and the crafting lists.</summary>
        internal static bool InCategory(ItemDrop.ItemData item, Category cat)
        {
            if (item == null) return false;
            if (cat == Category.All) return true;
            if (cat == Category.Smelter) return ChestFilter.IsSmelterItem(item);
            return CategoryOf(item) == cat;
        }

        private static readonly List<KeyValuePair<Text, int>> AmountLabels = new List<KeyValuePair<Text, int>>();
        private static bool _amountShift;

        private static string StepLabel(int step) => (step > 0 ? "+" : "") + step;

        private static void AmountButton(Transform panel, string label, float x, int step)
        {
            var b = UIFactory.Button(panel, "Amount" + label, label, 16, () => StepAmount(step), out var text);
            ((RectTransform)b.transform).TopLeft(x, 62, 36, 38);
            AmountLabels.Add(new KeyValuePair<Text, int>(text, step));
        }

        /// <summary>While Shift is held the Amount buttons show and use 10x steps (+1 becomes +10, +5 becomes +50).</summary>
        private static void UpdateAmountLabels()
        {
            bool shift = KeyInput.Shift;
            if (shift == _amountShift) return;
            _amountShift = shift;
            foreach (var kv in AmountLabels)
                if (kv.Key) kv.Key.text = StepLabel(shift ? kv.Value * 10 : kv.Value);
        }

        private static void StepAmount(int step)
        {
            if (KeyInput.Shift) step *= 10;
            int cur = TypedAmount;
            int next = Mathf.Clamp(cur + step, 0, 99999);
            if (cur == 0 && step < 0) next = 0;
            if (next <= 0) _amount.SetValue("");
            else _amount.SetValue(next.ToString());
        }

        private static void UpdateCategoryButtons()
        {
            foreach (var kv in CategoryButtons)
                if (kv.Value) kv.Value.color = kv.Key == _category ? UIFactory.ButtonActive : UIFactory.ButtonBg;
        }

        internal static Category CategoryOf(ItemDrop.ItemData item)
        {
            switch (item.m_shared.m_itemType)
            {
                case ItemDrop.ItemData.ItemType.Material: return Category.Materials;
                case ItemDrop.ItemData.ItemType.Consumable:
                case ItemDrop.ItemData.ItemType.Fish: return Category.Food;
                case ItemDrop.ItemData.ItemType.OneHandedWeapon:
                case ItemDrop.ItemData.ItemType.TwoHandedWeapon:
                case ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft:
                case ItemDrop.ItemData.ItemType.Bow:
                case ItemDrop.ItemData.ItemType.Shield:
                case ItemDrop.ItemData.ItemType.Torch:
                case ItemDrop.ItemData.ItemType.Ammo:
                case ItemDrop.ItemData.ItemType.AmmoNonEquipable:
                case ItemDrop.ItemData.ItemType.Attach_Atgeir: return Category.Weapons;
                case ItemDrop.ItemData.ItemType.Helmet:
                case ItemDrop.ItemData.ItemType.Chest:
                case ItemDrop.ItemData.ItemType.Legs:
                case ItemDrop.ItemData.ItemType.Hands:
                case ItemDrop.ItemData.ItemType.Shoulder:
                case ItemDrop.ItemData.ItemType.Utility:
                case ItemDrop.ItemData.ItemType.Trinket: return Category.Armor;
                case ItemDrop.ItemData.ItemType.Tool: return Category.Tools;
                case ItemDrop.ItemData.ItemType.Trophy: return Category.Trophies;
                default: return Category.Misc;
            }
        }

        private static void ShowTooltip(RectTransform anchor, ItemDrop.ItemData item, string extra = null)
        {
            if (_tooltip == null || anchor == null || item == null) return;
            string body;
            try { body = Util.Localize(item.GetTooltip()); }
            catch { body = ""; }
            string text = $"<size=18><b>{Util.ItemName(item)}</b></size>";
            if (item.m_quality > 1) text += $"  <color=#ffd966>quality {item.m_quality}</color>";
            text += "\n" + body.Trim();
            if (!string.IsNullOrEmpty(extra)) text += "\n\n" + extra;
            _tooltipText.text = text;

            const float width = 330f;
            _tooltip.sizeDelta = new Vector2(width, 100f);
            float h = Mathf.Min(_tooltipText.preferredHeight + 18f, PanelH - 20f);
            _tooltip.sizeDelta = new Vector2(width, h);

            // Place next to the hovered cell, inside the panel.
            var corners = new Vector3[4];
            anchor.GetWorldCorners(corners); // 0 = bottom-left, 2 = top-right
            Vector2 topRight = _panel.InverseTransformPoint(corners[2]);
            Vector2 topLeft = _panel.InverseTransformPoint(corners[1]);
            // panel pivot is centre -> convert to top-left based coordinates
            float x = topRight.x + PanelW / 2f + 8f;
            float y = PanelH / 2f - topRight.y;
            if (x + width > PanelW - 6f) x = topLeft.x + PanelW / 2f - width - 8f;
            x = Mathf.Clamp(x, 6f, PanelW - width - 6f);
            y = Mathf.Clamp(y, 6f, PanelH - h - 6f);
            _tooltip.anchoredPosition = new Vector2(x, -y);
            _tooltip.SetAsLastSibling();
            _tooltip.gameObject.SetActive(true);
        }

        private static void HideTooltip()
        {
            if (_tooltip) _tooltip.gameObject.SetActive(false);
        }

        private static void TidyChests()
        {
            Run("Tidy chests", null, (net, busy) =>
            {
                int freed = net.Tidy(out int moves);
                SetStatus((moves == 0 ? "Chests are already tidy" : $"Tidied chests: moved {moves} stacks, {freed} slots freed") + BusyNote(busy), 4f);
            });
        }

        private static SearchBox TextBox(Transform panel, string name, float x, float w, string placeholder)
        {
            var img = UIFactory.Image(panel, name, UIFactory.Dark);
            img.rectTransform.TopLeft(x, 62, w, 38);
            img.gameObject.AddComponent<Outline>().effectColor = UIFactory.Border;
            var text = UIFactory.Label(img.transform, "Text", "", 19, TextAnchor.MiddleLeft, UIFactory.TextColor);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.rectTransform.Place(Vector2.zero, Vector2.one, new Vector2(10, 0), new Vector2(-10, 0));
            var box = img.gameObject.AddComponent<SearchBox>();
            box.Display = text;
            box.Placeholder = placeholder;
            box.OnFocus = b => { if (b != _search && _search) _search.Focused = false; if (b != _amount && _amount) _amount.Focused = false; };
            return box;
        }

        private static void ScrollTop()
        {
            if (_storageScroll) _storageScroll.verticalNormalizedPosition = 1f;
            if (_craftScroll) _craftScroll.verticalNormalizedPosition = 1f;
        }

        private static void SelectTab(Tab tab)
        {
            _tab = tab;
            _storageView.SetActive(tab == Tab.Storage);
            if (_categoryRow) _categoryRow.SetActive(tab != Tab.Vaults); // categories filter storage and crafting
            if (_tidyButton) _tidyButton.SetActive(tab == Tab.Storage);
            HideTooltip();
            _craftView.SetActive(tab == Tab.Crafting || tab == Tab.Upgrade);
            if (_vaultView) _vaultView.SetActive(tab == Tab.Vaults);
            _tabStorage.GetComponent<Image>().color = tab == Tab.Storage ? UIFactory.ButtonActive : UIFactory.ButtonBg;
            _tabCrafting.GetComponent<Image>().color = tab == Tab.Crafting ? UIFactory.ButtonActive : UIFactory.ButtonBg;
            _tabUpgrade.GetComponent<Image>().color = tab == Tab.Upgrade ? UIFactory.ButtonActive : UIFactory.ButtonBg;
            if (_tabVaults) _tabVaults.GetComponent<Image>().color = tab == Tab.Vaults ? UIFactory.ButtonActive : UIFactory.ButtonBg;
            _dirty = true;
            ScrollTop();
        }

        private static void CycleSort()
        {
            _sort = (SortMode)(((int)_sort + 1) % 3);
            _sortLabel.text = "Sort: " + _sort;
            _dirty = true;
        }

        private static void SetStatus(string s, float seconds = 3f)
        {
            _status = s;
            _statusUntil = Time.time + seconds;
            if (Safety.Debug && !string.IsNullOrEmpty(s)) Diagnostics.Log("[Core] " + s);
        }

        private static void UpdateFooter()
        {
            if (!string.IsNullOrEmpty(_hover)) _footer.text = _hover;
            else if (Time.time < _statusUntil) _footer.text = _status;
            else _footer.text = "";
        }

        // ------------------------------------------------------------------ refresh
        private static void Refresh()
        {
            _net.SlotStats(out int used, out int total);
            int open = _net.BusyCount;
            string info = $"{_net.All.Count} chests • {used}/{total} slots";
            if (open > 0) info += $" • <color=#ff9a6a>{open} open by someone else</color>";
            _info.text = info;

            if (_tab == Tab.Storage) RefreshStorage();
            else if (_tab == Tab.Vaults) RefreshVaults();
            else RefreshCrafting();
            RefreshPlayer();
        }

        private static void RefreshStorage()
        {
            string filter = (_search.Value ?? "").Trim().ToLowerInvariant();
            var entries = _net.Aggregate();
            if (filter.Length > 0)
                entries = entries.Where(e => e.DisplayName.ToLowerInvariant().Contains(filter) ||
                                             e.Sample.m_shared.m_itemType.ToString().ToLowerInvariant().Contains(filter)).ToList();
            if (_category != Category.All)
                entries = entries.Where(e => InCategory(e.Sample, _category)).ToList();
            switch (_sort)
            {
                case SortMode.Name:
                    entries.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase));
                    break;
                case SortMode.Count:
                    entries.Sort((a, b) => b.Count != a.Count ? b.Count.CompareTo(a.Count) : string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase));
                    break;
                case SortMode.Type:
                    entries.Sort((a, b) =>
                    {
                        int c = a.Sample.m_shared.m_itemType.CompareTo(b.Sample.m_shared.m_itemType);
                        return c != 0 ? c : string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase);
                    });
                    break;
            }
            // Pinned items first (stable sort keeps the chosen order inside both groups).
            entries = entries.OrderByDescending(e => PinList.Contains(e.Sample)).ToList();
            _entries = entries;

            while (StorageCells.Count < entries.Count)
            {
                int index = StorageCells.Count;
                var cell = ItemCellView.Create(_storageContent, CellSize);
                cell.Cell.OnClick = b => OnStorageClick(index, b);
                cell.Cell.OnEnter = () => OnStorageHover(index);
                cell.Cell.OnExit = () => { _hover = ""; _hoverIndex = -1; HideTooltip(); };
                StorageCells.Add(cell);
            }
            for (int i = 0; i < StorageCells.Count; i++)
            {
                var cell = StorageCells[i];
                if (i >= entries.Count) { cell.Root.SetActive(false); continue; }
                var e = entries[i];
                cell.Root.SetActive(true);
                cell.Set(e.Sample, Util.ShortCount(e.Count), false, false);
                if (PinList.Contains(e.Sample)) cell.MarkPinned();
            }
        }

        // Every control, one per line: key on the left, what it does on the right. Two columns of groups.
        private static readonly string[][] HelpLeft =
        {
            new[] { "#Storage (left side)", "" },
            new[] { "Click item", "take a stack (or the Amount)" },
            new[] { "Shift + click item", "take all" },
            new[] { "Right-click item", "take one" },
            new[] { "Ctrl + click item", "show its chests for 20 s" },
            new[] { "Alt / middle-click item", "pin it to the top" },
            new[] { "Tidy chests", "merge stacks, fill filtered chests" },
            new[] { "", "" },
            new[] { "#Your inventory (right side)", "" },
            new[] { "Click your item", "store it (or the Amount)" },
            new[] { "Right-click your item", "toggle <color=#5ad966>KEEP</color>" },
            new[] { "Deposit all", "store all but kept / hotbar / equipped" },
            new[] { "Refill", "top up food, meads and ammo" },
            new[] { "Repair all", "repair with the stations in range" },
        };

        private static readonly string[][] HelpRight =
        {
            new[] { "#Crafting and Upgrade tabs", "" },
            new[] { "Craft", "craft once" },
            new[] { "Shift + Craft", "craft 10" },
            new[] { "Ctrl + Craft", "craft as many as possible" },
            new[] { "", "" },
            new[] { "#Amount box", "" },
            new[] { "-5 -1 +1 +5", "change the Amount" },
            new[] { "Hold Shift", "buttons step by 10 / 50" },
            new[] { "Right-click the box", "clear it" },
            new[] { "", "" },
            new[] { "#In the world", "" },
            new[] { "Shift + E on the core", "store everything, no window" },
            new[] { "K on a chest", "connect / disconnect it" },
            new[] { "L on a chest", "item filter, then category tags" },
            new[] { "Shift + L on a chest", "remove the filter" },
            new[] { "", "" },
            new[] { "#Window", "" },
            new[] { "Category buttons", "filter storage and crafting" },
            new[] { "Colour dots (top)", "obelisk glow colour, for everyone" },
            new[] { "Theme", "change the window colours" },
        };

        private static void BuildHelpOverlay(Transform panel, float x, float y, float w, float h)
        {
            var bg = UIFactory.Image(panel, "HelpOverlay", UIFactory.Dark);
            bg.rectTransform.TopLeft(x, y, w, h);
            bg.gameObject.AddComponent<Outline>().effectColor = UIFactory.Border;
            var title = UIFactory.Label(bg.transform, "Title", "Controls", 24, TextAnchor.MiddleLeft, UIFactory.Accent);
            title.rectTransform.TopLeft(20, 10, w - 40, 34);
            float colW = (w - 60) / 2f;
            HelpColumn(bg.transform, HelpLeft, 20, 54, colW, h - 100);
            HelpColumn(bg.transform, HelpRight, 40 + colW, 54, colW, h - 100);
            var close = UIFactory.Label(bg.transform, "Close", "Click <color=#f2d173>?</color> again to close", 15, TextAnchor.MiddleRight, UIFactory.TextDim);
            close.rectTransform.TopLeft(20, h - 40, w - 40, 30);
            _helpOverlay = bg.gameObject;
            _helpOverlay.SetActive(false);
        }

        private static void HelpColumn(Transform parent, string[][] lines, float x, float y, float w, float h)
        {
            var keys = new List<string>();
            var what = new List<string>();
            foreach (var l in lines)
            {
                if (l[0].StartsWith("#")) { keys.Add($"<b><color=#e8dcc4>{l[0].Substring(1)}</color></b>"); what.Add(""); }
                else { keys.Add(l[0]); what.Add(l[1]); }
            }
            var k = UIFactory.Label(parent, "Keys", string.Join("\n", keys.ToArray()), 18, TextAnchor.UpperLeft, UIFactory.KeyColor);
            k.rectTransform.TopLeft(x, y, w, h);
            k.horizontalOverflow = HorizontalWrapMode.Overflow;
            var t = UIFactory.Label(parent, "Text", string.Join("\n", what.ToArray()), 18, TextAnchor.UpperLeft, UIFactory.TextDim);
            t.rectTransform.TopLeft(x + w * 0.4f, y, w * 0.6f, h);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
        }

        private static void ToggleHelp()
        {
            if (_helpOverlay == null) return;
            bool show = !_helpOverlay.activeSelf;
            _helpOverlay.SetActive(show);
            if (show) _helpOverlay.transform.SetAsLastSibling();
            if (_tooltip) _tooltip.SetAsLastSibling();
            if (_helpButton) _helpButton.color = show ? UIFactory.ButtonActive : UIFactory.ButtonBg;
            HideTooltip();
        }

        private static void RefreshPlayer()
        {
            var player = Player.m_localPlayer;
            if (player == null) return;
            var inv = player.GetInventory();
            int w = inv.GetWidth(), h = inv.GetHeight();
            // Any inventory size (Valheim's own or extended by other mods): cells shrink so the grid and the
            // buttons always fit into the panel.
            float maxGridH = _bodyH - 42f - 10f - 44f - 8f;
            float size = Mathf.Min(PlayerCell, ((RightW - 24f) - (w - 1) * 2f) / w, maxGridH / Mathf.Max(1, h) - 2f);
            size = Mathf.Max(20f, Mathf.Floor(size)); // whole pixels, so the gaps between slots are all the same
            float gridH = h * (size + 2f);
            _playerGrid.sizeDelta = new Vector2(RightW - 24f, gridH);
            float depositY = 42f + gridH + 10f;
            _depositRT.anchoredPosition = new Vector2(12f, -depositY);
            _depositRT.SetAsLastSibling();
            float hintY = depositY + 52f;
            bool hint = _bodyH - hintY >= 28f;
            _helpHint.gameObject.SetActive(hint);
            if (hint) _helpHint.rectTransform.TopLeft(12f, hintY, RightW - 24f, 26f);

            int needed = w * h;
            while (PlayerCells.Count < needed)
            {
                int index = PlayerCells.Count;
                var cell = ItemCellView.Create(_playerGrid, size);
                cell.Cell.OnClick = b => OnPlayerClick(index, b);
                cell.Cell.OnEnter = () => OnPlayerHover(index);
                cell.Cell.OnExit = () => { _hover = ""; HideTooltip(); };
                PlayerCells.Add(cell);
            }

            var byPos = new Dictionary<int, ItemDrop.ItemData>();
            foreach (var it in inv.GetAllItems()) byPos[it.m_gridPos.y * w + it.m_gridPos.x] = it;

            for (int i = 0; i < PlayerCells.Count; i++)
            {
                var cell = PlayerCells[i];
                if (i >= needed) { cell.Root.SetActive(false); continue; }
                cell.Root.SetActive(true);
                int x = i % w, y = i / w;
                ((RectTransform)cell.Root.transform).TopLeft(x * (size + 2), y * (size + 2), size, size);
                byPos.TryGetValue(i, out var item);
                bool hotbar = y == 0 && ModConfig.KeepHotbar.Value;
                cell.Cell.SetNormal(hotbar ? UIFactory.HotbarCell : UIFactory.CellBg);
                if (item == null) cell.Clear();
                else cell.Set(item, item.m_shared.m_maxStackSize > 1 ? item.m_stack.ToString() : "", KeepList.Contains(item), item.m_equipped);
            }
        }

        private static void RefreshCrafting()
        {
            var stations = CoreCrafting.StationsNear(CurrentCore.transform.position);
            _stationsLabel.text = stations.Count == 0
                ? "No crafting stations in range — only recipes that need no station are shown."
                : "Stations in range: " + string.Join(", ", stations.Values.Select(s => $"{Util.Localize(s.m_name)} {s.GetLevel()}"));

            _options = _tab == Tab.Upgrade
                ? CoreCrafting.Upgrades(CurrentCore, _net, _search.Value)
                : CoreCrafting.Options(CurrentCore, _net, _search.Value);
            if (_category != Category.All)
                _options = _options.Where(o => InCategory(o.IsUpgrade ? o.UpgradeItem : o.Recipe.m_item.m_itemData, _category)).ToList();
            if (_tab == Tab.Upgrade && _options.Count == 0)
                _stationsLabel.text += "   —   nothing in your inventory can be upgraded here";
            while (CraftRows.Count < _options.Count)
            {
                int index = CraftRows.Count;
                var row = CraftRowView.Create(_craftContent);
                row.CraftButton.onClick.AddListener(() => OnCraftClick(index));
                row.Cell.OnEnter = () => OnCraftHover(index);
                row.Cell.OnExit = () => { _hover = ""; HideTooltip(); };
                CraftRows.Add(row);
            }
            for (int i = 0; i < CraftRows.Count; i++)
            {
                var row = CraftRows[i];
                if (i >= _options.Count) { row.Root.SetActive(false); continue; }
                row.Root.SetActive(true);
                row.Set(_options[i]);
            }
        }

        // ------------------------------------------------------------------ vaults tab
        private static void RefreshVaults()
        {
            var core = CurrentCore.transform.position;
            _vaults = _net.All.Where(c => c != null && Vault.Is(c) && Util.GetZDO(c) != null).ToList(); // nearest first
            int used = 0, total = 0;
            foreach (var v in _vaults) { used += Vault.UsedSlots(v); total += Vault.TotalSlots(v); }
            int others = _net.All.Count - _vaults.Count;
            _vaultsLabel.text = _vaults.Count == 0
                ? "No Rune Vaults in range - build some (Hammer → Crafting tab)."
                : $"{_vaults.Count} vault{(_vaults.Count == 1 ? "" : "s")} • {used}/{total} slots • {others} other chest{(others == 1 ? "" : "s")}";

            while (VaultRows.Count < _vaults.Count)
            {
                int index = VaultRows.Count;
                var row = CraftRowView.Create(_vaultContent);
                row.CraftButton.onClick.AddListener(() => OnVaultUpgrade(index));
                row.Cell.OnClick = _ => OnVaultLocate(index);
                row.Cell.OnEnter = () => OnVaultHover(index);
                row.Cell.OnExit = () => { _hover = ""; };
                VaultRows.Add(row);
            }
            var pinv = Player.m_localPlayer != null ? Player.m_localPlayer.GetInventory() : null;
            bool free = VaultTiers.UpgradesFree(Player.m_localPlayer);
            // Material counts once per refresh (one pass over all chests), not per vault and cost item.
            var have = _vaults.Count > 0 ? _net.CountsByName() : new Dictionary<string, int>();
            if (pinv != null && _vaults.Count > 0)
                foreach (var it in pinv.GetAllItems())
                {
                    if (it.m_equipped) continue;
                    have.TryGetValue(it.m_shared.m_name, out int n);
                    have[it.m_shared.m_name] = n + it.m_stack;
                }
            for (int i = 0; i < VaultRows.Count; i++)
            {
                var row = VaultRows[i];
                if (i >= _vaults.Count) { row.Root.SetActive(false); continue; }
                row.Root.SetActive(true);
                var v = _vaults[i];
                int tier = Vault.Tier(v);
                string mat = TierMaterial[Mathf.Clamp(tier, 1, TierMaterial.Length) - 1];
                int dist = Mathf.RoundToInt((v.transform.position - core).magnitude);
                row.Icon.sprite = VaultPiece.Icon;
                row.Icon.enabled = VaultPiece.Icon != null;
                row.Name.text = $"{VaultPiece.DisplayName} · Tier {tier} ({mat})   {Vault.UsedSlots(v)}/{Vault.TotalSlots(v)} slots" +
                                $"  <color=#8a7f6e>{dist} m</color>";

                var filter = ChestFilter.Get(v);
                string filterText = filter == null ? "" : $"<color=#ffd966>{ChestFilter.Describe(filter, 3)}</color>   ";
                var next = VaultTiers.Get(tier + 1);
                bool can = false;
                string nextText;
                if (next == null) nextText = "<color=#8a7f6e>Highest tier</color>";
                else
                {
                    can = true;
                    var parts = new List<string>();
                    foreach (var kv in VaultTiers.Costs(next))
                    {
                        string n = kv.Key.m_itemData.m_shared.m_name;
                        have.TryGetValue(n, out int got);
                        if (got < kv.Value && !free) can = false;
                        parts.Add($"<color={(got >= kv.Value || free ? "#bfe6a0" : "#ff8a6a")}>{Util.Localize(n)} {Util.ShortCount(got)}/{kv.Value}</color>");
                    }
                    var st = VaultTiers.StationPrefab(next);
                    if (st != null)
                    {
                        bool near = CraftingStation.HaveBuildStationInRange(st.m_name, v.transform.position) != null;
                        if (!near) can = false;
                        parts.Add(near ? $"<color=#bfe6a0>{Util.Localize(st.m_name)} in range</color>"
                                       : $"<color=#ff8a6a>needs a {Util.Localize(st.m_name)} near it</color>");
                    }
                    nextText = $"Next: Tier {next.Number} – " + string.Join("  ", parts.ToArray());
                }
                row.Reqs.text = filterText + nextText;
                row.CraftLabel.text = next == null ? "Max" : can ? "Upgrade" : "—";
                row.CraftButton.GetComponent<Image>().color = can ? UIFactory.ButtonActive : UIFactory.ButtonBg;
            }
        }

        private static void OnVaultHover(int index)
        {
            if (index >= _vaults.Count) return;
            _hover = $"<b>{VaultPiece.DisplayName}</b> tier {Vault.Tier(_vaults[index])}   <color=#a89c88>•   Click: show it (glows 20 s)   •   Upgrade: materials from your inventory and the chests</color>";
        }

        private static void OnVaultLocate(int index)
        {
            if (index >= _vaults.Count || _vaults[index] == null) return;
            Locator.Highlight(new[] { _vaults[index] }, 20f);
            SetStatus("The vault glows for 20 s");
        }

        private static void OnVaultUpgrade(int index)
        {
            Unfocus();
            if (index >= _vaults.Count || _vaults[index] == null) return;
            VaultTiers.TryUpgrade(_vaults[index], msg => { SetStatus(msg, 4f); _dirty = true; });
        }

        private static void MoveIntoVaults()
        {
            Run("Move into vaults", null, (net, busy) =>
            {
                int moves = net.MoveIntoVaults(out var emptied);
                if (emptied.Count > 0) Locator.Highlight(emptied, 20f);
                SetStatus(moves == 0
                    ? "Nothing to move: the vaults are full, or the chests' filters keep their items" + BusyNote(busy)
                    : $"Moved {moves} stack{(moves == 1 ? "" : "s")} into vaults – {emptied.Count} chest{(emptied.Count == 1 ? " is" : "s are")} empty now and glow for 20 s" + BusyNote(busy), 6f);
            });
        }

        // ------------------------------------------------------------------ interactions
        private static void OnStorageHover(int index)
        {
            _hoverIndex = index;
            if (index >= _entries.Count) return;
            var e = _entries[index];
            string q = e.Sample.m_quality > 1 ? $" (quality {e.Sample.m_quality})" : "";
            int typed = TypedAmount;
            string left = typed > 0 ? $"Left: take {typed}" : "Left: take stack";
            _hover = $"<b>{e.DisplayName}</b>{q}  ×{e.Count}  <color=#a89c88>in {e.Chests} chest{(e.Chests == 1 ? "" : "s")}   •   {left}   Shift: all   Right: one   Ctrl: show chests   Alt: pin</color>";
            if (index < StorageCells.Count)
                ShowTooltip((RectTransform)StorageCells[index].Root.transform, e.Sample,
                    $"<color=#a89c88>{e.Count} stored in {e.Chests} chest{(e.Chests == 1 ? "" : "s")}</color>");
        }

        private static void OnStorageClick(int index, PointerEventData.InputButton button)
        {
            Unfocus();
            if (index >= _entries.Count) return;
            var e = _entries[index];
            var player = Player.m_localPlayer;
            if (player == null) return;

            bool alt = KeyInput.GetKey(KeyCode.LeftAlt) || KeyInput.GetKey(KeyCode.RightAlt);
            if (button == PointerEventData.InputButton.Middle || (alt && button == PointerEventData.InputButton.Left))
            {
                bool pinned = PinList.Toggle(e.Sample);
                SetStatus(pinned ? $"Pinned {e.DisplayName}" : $"Unpinned {e.DisplayName}");
                _dirty = true;
                return;
            }
            if (button == PointerEventData.InputButton.Left && KeyInput.Ctrl)
            {
                var chests = _net.Holding(e.Key);
                Locator.Highlight(chests, 20f);
                SetStatus($"{e.DisplayName}: {chests.Count} chest{(chests.Count == 1 ? "" : "s")} glowing for 20 s");
                return;
            }

            int amount;
            if (button == PointerEventData.InputButton.Right) amount = 1;
            else if (KeyInput.Shift) amount = e.Count;
            else if (TypedAmount > 0) amount = Mathf.Min(e.Count, TypedAmount);
            else amount = Mathf.Min(e.Count, Mathf.Max(1, e.Sample.m_shared.m_maxStackSize));

            string key = e.Key, display = e.DisplayName;
            Run("Take", _net.Holding(key), (net, busy) =>
            {
                var p = Player.m_localPlayer;
                int moved = net.Take(key, amount, p.GetInventory());
                if (moved <= 0) SetStatus(busy > 0 ? "<color=#ff9a6a>Those chests are in use by someone else right now - try again in a moment</color>" : "<color=#ff9a6a>Your inventory is full</color>");
                else SetStatus($"Took {moved}× {display}" + (moved < amount ? BusyNote(busy) : ""));
            });
        }

        private static ItemDrop.ItemData PlayerItemAt(int index)
        {
            var player = Player.m_localPlayer;
            if (player == null) return null;
            var inv = player.GetInventory();
            int w = inv.GetWidth();
            return inv.GetItemAt(index % w, index / w);
        }

        private static void OnPlayerHover(int index)
        {
            var it = PlayerItemAt(index);
            if (it == null) { _hover = ""; HideTooltip(); return; }
            string keep = KeepList.Contains(it) ? " <color=#5ad966>[KEEP]</color>" : "";
            string eq = it.m_equipped ? " <color=#8ac8ff>[equipped]</color>" : "";
            if (index < PlayerCells.Count) ShowTooltip((RectTransform)PlayerCells[index].Root.transform, it);
            _hover = $"<b>{Util.ItemName(it)}</b> ×{it.m_stack}{keep}{eq}   <color=#a89c88>•   {(TypedAmount > 0 ? $"Left: store {TypedAmount}" : "Left: store")}   Right: toggle keep</color>";
        }

        private static void OnPlayerClick(int index, PointerEventData.InputButton button)
        {
            Unfocus();
            var it = PlayerItemAt(index);
            var player = Player.m_localPlayer;
            if (it == null || player == null) return;

            if (button == PointerEventData.InputButton.Right)
            {
                bool now = KeepList.Toggle(it);
                SetStatus(now ? $"{Util.ItemName(it)} will be kept" : $"{Util.ItemName(it)} is no longer kept");
                _dirty = true;
                OnPlayerHover(index);
                return;
            }
            if (button != PointerEventData.InputButton.Left) return;
            if (it.m_equipped)
            {
                SetStatus("<color=#ff9a6a>Unequip the item first</color>");
                return;
            }
            string name = Util.ItemName(it);
            int want = TypedAmount > 0 ? Mathf.Min(TypedAmount, it.m_stack) : it.m_stack;
            Run("Store", _net.DepositTargets(it, want), (net, busy) =>
            {
                var p = Player.m_localPlayer;
                if (!p.GetInventory().ContainsItem(it)) return; // moved or used up in the meantime
                int w = Mathf.Min(want, it.m_stack);
                int n = net.Deposit(p.GetInventory(), it, w);
                if (n <= 0) SetStatus("<color=#ff9a6a>No room in the connected chests</color>" + BusyNote(busy));
                else if (n < w) SetStatus($"Stored {n}× {name} ({w - n} did not fit)" + BusyNote(busy));
                else SetStatus($"Stored {n}× {name}");
            });
        }

        private static void DepositAll()
        {
            var player = Player.m_localPlayer;
            if (player == null) return;
            Run("Deposit all", null, (net, busy) =>
            {
                net.DepositAll(Player.m_localPlayer, out int items, out int stacks, out int leftover);
                string msg = items > 0 ? $"Stored {items} items ({stacks} stacks)" : "Nothing to store";
                if (leftover > 0) msg += $" — <color=#ff9a6a>{leftover} did not fit</color>" + BusyNote(busy);
                SetStatus(msg, 4f);
            });
        }

        private static void Refill()
        {
            var player = Player.m_localPlayer;
            if (player == null) return;
            var carried = new HashSet<string>(player.GetInventory().GetAllItems().Where(StorageNetwork.IsRefillable).Select(i => i.m_shared.m_name));
            Run("Refill", _net.HoldingAny(carried), (net, busy) =>
            {
                net.Refill(Player.m_localPlayer.GetInventory(), out int items, out int stacks);
                SetStatus(items > 0 ? $"Refilled {stacks} stack{(stacks == 1 ? "" : "s")} (+{items} items)" + BusyNote(busy)
                                    : "Nothing to refill (food, meads and ammo are already full or not in storage)" + BusyNote(busy), 4f);
            });
        }

        private static void RepairAll()
        {
            CoreRepair.RepairAll(CurrentCore, out int repaired, out string problems);
            string msg = repaired > 0 ? $"Repaired {repaired} item{(repaired == 1 ? "" : "s")}" : "Nothing repaired";
            if (!string.IsNullOrEmpty(problems)) msg += $" <color=#ff9a6a>— {problems}</color>";
            else if (repaired == 0) msg = "Nothing needs repairing";
            SetStatus(msg, 5f);
            _dirty = true;
        }

        private static void OnCraftHover(int index)
        {
            if (index >= _options.Count) return;
            var o = _options[index];
            var desc = Util.Localize(o.Recipe.m_item.m_itemData.m_shared.m_description);
            if (desc.Length > 140) desc = desc.Substring(0, 137) + "...";
            _hover = $"<b>{o.Name}</b>  <color=#a89c88>{desc}</color>";
            if (index < CraftRows.Count)
                ShowTooltip((RectTransform)CraftRows[index].Root.transform, o.IsUpgrade ? o.UpgradeItem : o.Recipe.m_item.m_itemData);
        }

        private static void OnCraftClick(int index)
        {
            Unfocus();
            if (index >= _options.Count) return;
            var o = _options[index];
            if (!o.CanCraft)
            {
                SetStatus(o.StationProblem ?? "<color=#ff9a6a>Missing materials</color>");
                return;
            }
            var ingredients = _net.HoldingAny(new HashSet<string>(o.Reqs.Select(r => r.Name)));
            if (o.IsUpgrade)
            {
                Run("Upgrade", ingredients, (net, busy) =>
                {
                    bool ok = CoreCrafting.Upgrade(o, net);
                    SetStatus(ok ? $"Upgraded {o.Name} to quality {o.Quality}" : "<color=#ff9a6a>Could not upgrade - materials missing</color>" + BusyNote(busy));
                });
                return;
            }
            int times = KeyInput.Ctrl ? o.MaxCrafts : KeyInput.Shift ? Mathf.Min(10, o.MaxCrafts) : 1;
            Run("Craft", ingredients, (net, busy) =>
            {
                int n = CoreCrafting.Craft(o, times, net, out int items);
                SetStatus(n > 0 ? $"Crafted {Mathf.Max(n, items)}× {o.Name}" + (n < times ? BusyNote(busy) : "")
                                : "<color=#ff9a6a>Could not craft - materials missing</color>" + BusyNote(busy));
            });
        }
    }

    // ---------------------------------------------------------------------- views
    internal class ItemCellView
    {
        public GameObject Root;
        public UICell Cell;
        public Image Icon;
        public Text Count;
        public Text Quality;
        public Text Badge;
        public Outline Border;

        public static ItemCellView Create(Transform parent, float size)
        {
            var v = new ItemCellView();
            var bg = UIFactory.Image(parent, "Cell", UIFactory.CellBg);
            ((RectTransform)bg.transform).sizeDelta = new Vector2(size, size);
            v.Root = bg.gameObject;
            v.Border = bg.gameObject.AddComponent<Outline>();
            v.Border.effectColor = new Color(0, 0, 0, 0.5f);
            v.Border.effectDistance = new Vector2(1, -1);
            v.Cell = bg.gameObject.AddComponent<UICell>();
            v.Cell.Background = bg;

            v.Icon = UIFactory.Image(bg.transform, "Icon", Color.white);
            v.Icon.rectTransform.Fill(size * 0.1f);
            v.Icon.raycastTarget = false;
            v.Icon.preserveAspect = true;

            int fs = Mathf.RoundToInt(size * 0.26f);
            v.Count = UIFactory.Label(bg.transform, "Count", "", fs, TextAnchor.LowerRight, Color.white);
            v.Count.rectTransform.Fill(3);
            v.Quality = UIFactory.Label(bg.transform, "Quality", "", fs, TextAnchor.UpperLeft, new Color(1f, 0.85f, 0.4f));
            v.Quality.rectTransform.Fill(3);
            v.Badge = UIFactory.Label(bg.transform, "Badge", "", fs, TextAnchor.UpperRight, UIFactory.KeepColor);
            v.Badge.rectTransform.Fill(3);
            return v;
        }

        public void Set(ItemDrop.ItemData item, string count, bool keep, bool equipped)
        {
            Sprite icon = null;
            try { icon = item.GetIcon(); } catch { }
            Icon.sprite = icon;
            Icon.enabled = icon != null;
            Count.text = count;
            Quality.text = item.m_quality > 1 ? item.m_quality.ToString() : "";
            if (equipped) { Badge.text = "E"; Badge.color = new Color(0.55f, 0.8f, 1f); }
            else if (keep) { Badge.text = "K"; Badge.color = UIFactory.KeepColor; }
            else Badge.text = "";
            Border.effectColor = keep ? UIFactory.KeepColor : new Color(0, 0, 0, 0.5f);
            Border.effectDistance = keep ? new Vector2(2, -2) : new Vector2(1, -1);
        }

        public void MarkPinned()
        {
            Border.effectColor = new Color(1f, 0.8f, 0.3f, 1f);
            Border.effectDistance = new Vector2(2, -2);
            if (string.IsNullOrEmpty(Badge.text)) { Badge.text = "P"; Badge.color = new Color(1f, 0.8f, 0.3f); }
        }

        public void Clear()
        {
            Icon.sprite = null;
            Icon.enabled = false;
            Count.text = "";
            Quality.text = "";
            Badge.text = "";
            Border.effectColor = new Color(0, 0, 0, 0.5f);
            Border.effectDistance = new Vector2(1, -1);
        }
    }

    internal class CraftRowView
    {
        public GameObject Root;
        public UICell Cell;
        public Image Icon;
        public Text Name, Reqs, Status;
        public Button CraftButton;
        public Text CraftLabel;

        public static CraftRowView Create(Transform parent)
        {
            var v = new CraftRowView();
            var bg = UIFactory.Image(parent, "Row", UIFactory.CellBg);
            ((RectTransform)bg.transform).sizeDelta = new Vector2(0, 62);
            var le = bg.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 62;
            le.minHeight = 62;
            v.Root = bg.gameObject;
            v.Cell = bg.gameObject.AddComponent<UICell>();
            v.Cell.Background = bg;

            v.Icon = UIFactory.Image(bg.transform, "Icon", Color.white);
            v.Icon.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(8, -25), new Vector2(58, 25));
            v.Icon.raycastTarget = false;
            v.Icon.preserveAspect = true;

            v.Name = UIFactory.Label(bg.transform, "Name", "", 19, TextAnchor.UpperLeft, UIFactory.TextColor);
            v.Name.rectTransform.Place(new Vector2(0, 0), new Vector2(1, 1), new Vector2(68, 30), new Vector2(-130, -5));
            v.Reqs = UIFactory.Label(bg.transform, "Reqs", "", 15, TextAnchor.LowerLeft, UIFactory.TextDim);
            v.Reqs.rectTransform.Place(new Vector2(0, 0), new Vector2(1, 1), new Vector2(68, 5), new Vector2(-130, -30));
            v.Reqs.horizontalOverflow = HorizontalWrapMode.Overflow;

            v.CraftButton = UIFactory.Button(bg.transform, "Craft", "Craft", 18, null, out v.CraftLabel);
            ((RectTransform)v.CraftButton.transform).Place(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-120, -20), new Vector2(-10, 20));
            return v;
        }

        public void Set(CraftOption o)
        {
            var r = o.Recipe;
            Sprite icon = null;
            try { icon = r.m_item.m_itemData.GetIcon(); } catch { }
            Icon.sprite = icon;
            Icon.enabled = icon != null;

            string amount = o.IsUpgrade ? $"  <color=#ffd966>quality {o.Quality - 1} → {o.Quality}</color>"
                          : r.m_amount > 1 ? $" ×{r.m_amount}" : "";
            string station = o.Station != null ? $"  <color=#8a7f6e>({Util.Localize(o.Station.m_name)})</color>" : "";
            Name.text = (o.CanCraft ? o.Name : $"<color=#8a7f6e>{o.Name}</color>") + amount + station;

            var parts = new List<string>();
            foreach (var q in o.Reqs)
            {
                string col = q.Have >= q.Need ? "#bfe6a0" : "#ff8a6a";
                parts.Add($"<color={col}>{Util.Localize(q.Item.m_itemData.m_shared.m_name)} {Util.ShortCount(q.Have)}/{q.Need}</color>");
            }
            string sep = o.OnlyOneIngredient ? "  or  " : "   ";
            string reqText = string.Join(sep, parts.ToArray());
            if (o.StationProblem != null) reqText = $"<color=#ff9a6a>{o.StationProblem}</color>   " + reqText;
            Reqs.text = reqText;

            if (o.IsUpgrade) CraftLabel.text = o.CanCraft ? "Upgrade" : "—";
            else CraftLabel.text = o.CanCraft ? (o.MaxCrafts > 1 ? $"Craft ({Util.ShortCount(o.MaxCrafts)})" : "Craft") : "—";
            CraftButton.GetComponent<Image>().color = o.CanCraft ? UIFactory.ButtonActive : UIFactory.ButtonBg;
        }
    }
}
