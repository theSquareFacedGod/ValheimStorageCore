using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;

namespace StorageCore
{
    /// <summary>
    /// Every text the player sees, in the chosen language (GitHub issue #2). English lives in this file; German,
    /// Simplified Chinese, Russian and Spanish are embedded resources (lang/*.yaml). A player can override any text with
    /// BepInEx/config/StorageCore.translation.&lt;Language&gt;.yaml (written by the WriteTranslationFile setting), which also
    /// works for languages the mod does not ship. Missing texts fall back to English, so an incomplete file never breaks
    /// the UI. Log lines stay English on purpose (bug reports must be readable).
    /// </summary>
    internal static class Tr
    {
        /// <summary>Values of the Language setting the window's language button cycles through ("Auto" = the game's language).</summary>
        public static readonly string[] Choices = { "Auto", "English", "German", "Chinese", "Russian", "Spanish" };

        /// <summary>Name of each choice in its own language, for the language button.</summary>
        private static readonly Dictionary<string, string> NativeNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Auto", "Auto" }, { "English", "English" }, { "German", "Deutsch" }, { "Chinese", "简体中文" },
            { "Russian", "Русский" }, { "Spanish", "Español" },
        };

        // Language-independent names of the build pieces. Valheim saves a character's known pieces by this name, so it
        // must never depend on the language; the visible text is added to Valheim's own localization (AddWords).
        public const string TokenCore = "$storagecore_piece_core";
        public const string TokenCoreTall = "$storagecore_piece_core4m";
        public const string TokenCoreClassic = "$storagecore_piece_classic";
        public const string TokenVault = "$storagecore_piece_vault";
        public const string TokenDescCore = "$storagecore_desc_core";
        public const string TokenDescCoreTall = "$storagecore_desc_core4m";
        public const string TokenDescCoreClassic = "$storagecore_desc_classic";
        public const string TokenDescVault = "$storagecore_desc_vault";

        /// <summary>Piece names before 1.3.0 (plain English), mapped to the tokens, for characters that already knew them.</summary>
        private static readonly string[][] OldPieceNames =
        {
            new[] { "Storage Core", TokenCore }, new[] { "Storage Core (4 m)", TokenCoreTall },
            new[] { "Storage Core (Classic)", TokenCoreClassic }, new[] { "Rune Vault", TokenVault },
        };

        private static Dictionary<string, string> _english;
        private static List<string> _order;                      // keys in table order, "#..." = group comment
        private static Dictionary<string, string> _current = new Dictionary<string, string>();
        private static string _language;                        // language whose texts are loaded (null = not loaded)
        private static bool _hooked;
        private static readonly HashSet<string> BadFormat = new HashSet<string>();

        /// <summary>Raised after the texts were reloaded for another language (windows rebuild themselves).</summary>
        public static event Action Changed;

        /// <summary>Language the texts are shown in right now (a Valheim language name such as "German").</summary>
        public static string Language { get { EnsureLoaded(); return _language; } }

        // ------------------------------------------------------------------ lookup
        /// <summary>The text for <paramref name="key"/> in the current language, English if it is not translated.</summary>
        public static string T(string key)
        {
            EnsureLoaded();
            if (_current.TryGetValue(key, out var s)) return s;
            if (English.TryGetValue(key, out s)) return s;
            return key;
        }

        /// <summary>T with {0}, {1} ... filled in. A translation with broken placeholders falls back to English.</summary>
        public static string F(string key, params object[] args)
        {
            string text = T(key);
            try { return string.Format(text, args); }
            catch (FormatException)
            {
                if (BadFormat.Add(key)) Plugin.Log.LogWarning($"Translation of '{key}' for {_language} has broken placeholders - English is used for it");
                try { return string.Format(English.TryGetValue(key, out var en) ? en : key, args); }
                catch (FormatException) { return text; }
            }
        }

        /// <summary>F with a count: uses "key.one" when <paramref name="count"/> is 1 (if the language has that form).</summary>
        public static string N(string key, long count, params object[] args)
        {
            if (count == 1)
            {
                EnsureLoaded();
                string one = key + ".one";
                if (_current.ContainsKey(one) || (!_current.ContainsKey(key) && English.ContainsKey(one))) return F(one, args);
            }
            return F(key, args);
        }

        /// <summary>Category name for buttons, chest tags and messages.</summary>
        public static string Cat(StorageUI.Category cat) => T("cat." + cat);

        /// <summary>Category name from a stored tag ("Food" ...); unknown names are shown as they are.</summary>
        public static string CatName(string name) => English.ContainsKey("cat." + name) ? T("cat." + name) : name;

        /// <summary>Text for the language button: the native name of the setting, "Auto (Deutsch)" when it follows the game.</summary>
        public static string ButtonText()
        {
            string setting = Setting;
            string lang = Language;
            string native = NativeNames.TryGetValue(lang, out var n) ? n : lang;
            return setting.Equals("Auto", StringComparison.OrdinalIgnoreCase) ? $"Auto ({native})" : native;
        }

        /// <summary>The window's language button: next entry of <see cref="Choices"/> (saved in StorageCore.cfg).</summary>
        public static void CycleLanguage()
        {
            int i = Array.FindIndex(Choices, c => c.Equals(Setting, StringComparison.OrdinalIgnoreCase));
            ModConfig.Language.Value = Choices[(i + 1) % Choices.Length]; // SettingChanged reloads
        }

        private static string Setting => ModConfig.Language != null && !string.IsNullOrWhiteSpace(ModConfig.Language.Value)
            ? ModConfig.Language.Value.Trim() : "Auto";

        // ------------------------------------------------------------------ loading
        /// <summary>Hooks the setting; texts load lazily on first use (Valheim's language is not known at plugin load).</summary>
        public static void Init()
        {
            if (_hooked) return;
            _hooked = true;
            ModConfig.Language.SettingChanged += (_, __) => Reload();
            ModConfig.WriteTranslationFile.SettingChanged += (_, __) => { if (ModConfig.WriteTranslationFile.Value) WriteTemplate(Language); };
        }

        private static void EnsureLoaded()
        {
            if (_language == null) Load(ResolveLanguage(null));
        }

        private static string ResolveLanguage(string gameLanguage)
        {
            string s = Setting;
            // "german" typed by hand must still find the built-in German texts (resource names are case-sensitive)
            foreach (var c in Choices) if (c.Equals(s, StringComparison.OrdinalIgnoreCase)) { s = c; break; }
            if (!s.Equals("Auto", StringComparison.OrdinalIgnoreCase)) return s;
            if (!string.IsNullOrEmpty(gameLanguage)) return gameLanguage;
            try { return Localization.instance?.GetSelectedLanguage() ?? "English"; }
            catch { return "English"; }
        }

        /// <summary>Loads the texts for the language the setting asks for and tells the windows to rebuild.</summary>
        public static void Reload(string gameLanguage = null)
        {
            string lang = ResolveLanguage(gameLanguage);
            bool changed = !string.Equals(lang, _language, StringComparison.OrdinalIgnoreCase);
            Load(lang);
            if (!changed) return;
            AddWords();
            try { Changed?.Invoke(); } catch (Exception e) { Plugin.Log.LogError(e); }
        }

        private static void Load(string lang)
        {
            _language = lang;
            BadFormat.Clear();
            var texts = new Dictionary<string, string>();
            if (!lang.Equals("English", StringComparison.OrdinalIgnoreCase))
            {
                string builtin = ReadResource(lang);
                if (builtin != null) Parse(builtin, texts, "built-in " + lang);
            }
            string user = UserFile(lang);
            try { if (File.Exists(user)) Parse(File.ReadAllText(user, Encoding.UTF8), texts, Path.GetFileName(user)); }
            catch (Exception e) { Plugin.Log.LogWarning($"Could not read {user}: {e.Message}"); }
            _current = texts;
            if (Safety.Debug) Diagnostics.Log($"[Language] {lang}: {texts.Count(kv => English.ContainsKey(kv.Key))} of {English.Count} texts translated");
            if (ModConfig.WriteTranslationFile != null && ModConfig.WriteTranslationFile.Value) WriteTemplate(lang);
        }

        private static string UserFile(string lang) => Path.Combine(Paths.ConfigPath, $"StorageCore.translation.{lang}.yaml");

        private static string ReadResource(string lang)
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"StorageCore.lang.{lang}.yaml"))
                {
                    if (s == null) return null;
                    using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Could not read the built-in {lang} texts: {e.Message}"); return null; }
        }

        /// <summary>
        /// Reads the simple YAML subset the files use: one <c>key: "text"</c> per line, # comments. Quoted values know
        /// \" \\ \n \t; single-quoted and plain values are taken as they are. Unknown keys are kept (harmless).
        /// </summary>
        private static void Parse(string content, Dictionary<string, string> into, string source)
        {
            int bad = 0, line = 0;
            foreach (var raw in content.Replace("\r\n", "\n").Split('\n'))
            {
                line++;
                string l = raw.Trim().TrimStart('\uFEFF');
                if (l.Length == 0 || l[0] == '#') continue;
                int colon = l.IndexOf(':');
                if (colon <= 0) { bad++; continue; }
                string key = l.Substring(0, colon).Trim().Trim('"', '\'');
                string value = l.Substring(colon + 1).Trim();
                if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"') value = Unescape(value.Substring(1, value.Length - 2));
                else if (value.Length >= 2 && value[0] == '\'' && value[value.Length - 1] == '\'') value = value.Substring(1, value.Length - 2).Replace("''", "'");
                if (key.Length == 0) { bad++; continue; }
                into[key] = value;
            }
            if (bad > 0) Plugin.Log.LogWarning($"Translation {source}: {bad} line(s) could not be read (expected key: \"text\")");
        }

        private static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i == s.Length - 1) { sb.Append(c); continue; }
                char n = s[++i];
                sb.Append(n == 'n' ? '\n' : n == 't' ? '\t' : n);
            }
            return sb.ToString();
        }

        private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\t", "\\t");

        /// <summary>
        /// Writes BepInEx/config/StorageCore.translation.&lt;lang&gt;.yaml with every text in its current form (built-in
        /// translation or English). An existing file is never overwritten: only keys it does not have yet are appended.
        /// </summary>
        public static void WriteTemplate(string lang)
        {
            try
            {
                string path = UserFile(lang);
                var have = new Dictionary<string, string>();
                bool exists = File.Exists(path);
                if (exists) Parse(File.ReadAllText(path, Encoding.UTF8), have, Path.GetFileName(path));
                var sb = new StringBuilder();
                if (!exists)
                {
                    sb.Append("# Storage Core texts for ").Append(lang).Append(" (Valheim's language name).\n");
                    sb.Append("# Change the text in quotes; keep {0}, {1} ... and <color=...> tags. Delete a line to use the built-in text.\n");
                    sb.Append("# \"key.one\" lines are used when the number is 1. This file is read when the game starts or the language changes.\n");
                }
                else sb.Append("\n# Added by Storage Core ").Append(Plugin.ModVersion).Append(" (new texts)\n");
                int added = 0;
                string pendingGroup = null;
                foreach (var key in Order)
                {
                    if (key.StartsWith("#")) { pendingGroup = key; continue; }
                    if (have.ContainsKey(key)) continue;
                    if (pendingGroup != null && !exists) { sb.Append('\n').Append(pendingGroup).Append('\n'); }
                    pendingGroup = null;
                    string text = _current != null && lang.Equals(_language, StringComparison.OrdinalIgnoreCase) && _current.TryGetValue(key, out var t) ? t : English[key];
                    sb.Append(key).Append(": \"").Append(Escape(text)).Append("\"\n");
                    added++;
                }
                if (added == 0) return;
                if (exists) File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
                else File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                Plugin.Log.LogInfo($"Translation file {(exists ? "updated" : "written")}: {path} ({added} texts)");
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Could not write the translation file: {e.Message}"); }
        }

        // ------------------------------------------------------------------ Valheim integration
        private static readonly MethodInfo AddWordMethod = AccessTools.Method(typeof(Localization), "AddWord");
        private static readonly FieldInfo TranslationsField = AccessTools.Field(typeof(Localization), "m_translations");
        private static readonly FieldInfo CacheField = AccessTools.Field(typeof(Localization), "m_cache");
        private static readonly FieldInfo KnownRecipesField = AccessTools.Field(typeof(Player), "m_knownRecipes");

        /// <summary>Puts the piece names and descriptions into Valheim's localization (build menu, hover, messages).</summary>
        public static void AddWords(float radius = -1f, Localization loc = null)
        {
            try
            {
                if (loc == null) loc = Localization.instance;
                if (loc == null) return;
                string r = (radius >= 0f ? radius : ConfigSync.CoreRadius).ToString("0");
                Word(loc, TokenCore, T("core.name"));
                Word(loc, TokenCoreTall, T("core.name.tall"));
                Word(loc, TokenCoreClassic, T("core.name.classic"));
                Word(loc, TokenVault, T("vault.name"));
                Word(loc, TokenDescCore, F("core.desc", r) + " " + T("core.desc.normal"));
                Word(loc, TokenDescCoreTall, F("core.desc", r) + " " + T("core.desc.tall"));
                Word(loc, TokenDescCoreClassic, F("core.desc", r) + " " + T("core.desc.classic"));
                Word(loc, TokenDescVault, T("vault.desc"));
                // Valheim caches localized strings; drop them so the build menu shows the new texts.
                var cache = CacheField?.GetValue(loc);
                cache?.GetType().GetMethod("EvictAll")?.Invoke(cache, null);
            }
            catch (Exception e) { Diagnostics.Error("Piece names (localization)", e); }
        }

        private static void Word(Localization loc, string token, string text)
        {
            string key = token.Substring(1);
            if (AddWordMethod != null) { AddWordMethod.Invoke(loc, new object[] { key, text }); return; }
            if (TranslationsField?.GetValue(loc) is Dictionary<string, string> d) d[key] = text;
        }

        /// <summary>
        /// Valheim (re)loaded a language: its word list was cleared, and with Language = Auto our texts change too.
        /// Valheim also calls this from inside the Localization constructor, before Localization.instance is set, so
        /// only the instance and language passed in may be used here (Localization.instance would construct it again).
        /// </summary>
        public static void Localization_SetupLanguage_Postfix(Localization __instance, string language)
        {
            try
            {
                string lang = ResolveLanguage(language);
                bool changed = _language != null && !lang.Equals(_language, StringComparison.OrdinalIgnoreCase);
                if (_language == null || changed) Load(lang);
                AddWords(-1f, __instance);
                if (changed) Changed?.Invoke();
            }
            catch (Exception e) { Diagnostics.Error("Language change", e); }
        }

        /// <summary>Characters that knew the pieces under their old English names keep knowing them (no "new piece" popup).</summary>
        public static void Player_Load_Postfix(Player __instance)
        {
            try
            {
                if (!(KnownRecipesField?.GetValue(__instance) is HashSet<string> known)) return;
                int added = 0;
                foreach (var pair in OldPieceNames)
                    if (known.Contains(pair[0]) && known.Add(pair[1])) added++;
                if (added > 0 && Safety.Debug) Diagnostics.Log($"[Language] {added} known Storage Core piece(s) carried over to the language-independent names");
            }
            catch (Exception e) { Diagnostics.Error("Known pieces migration", e); }
        }

        // ------------------------------------------------------------------ English texts
        private static Dictionary<string, string> English { get { if (_english == null) BuildEnglish(); return _english; } }
        private static List<string> Order { get { if (_order == null) BuildEnglish(); return _order; } }

        /// <summary>Number of texts (for the settings summary in the log).</summary>
        public static int Count => English.Count;

        private static void BuildEnglish()
        {
            var d = new Dictionary<string, string>();
            var order = new List<string>();
            void G(string group) => order.Add("# " + group);
            void E(string key, string text) { d[key] = text; order.Add(key); }

            G("Build pieces");
            E("core.name", "Storage Core");
            E("core.name.tall", "Storage Core (4 m)");
            E("core.name.classic", "Storage Core (Classic)");
            E("core.desc", "Connects every chest you can access within {0} m. Search, take, deposit and craft from one place.");
            E("core.desc.normal", "A rune-carved storage obelisk.");
            E("core.desc.tall", "A towering 4 m rune-carved storage obelisk.");
            E("core.desc.classic", "Classic vanilla look.");
            E("vault.name", "Rune Vault");
            E("vault.desc", "Stone storage block for the Storage Core: 16 slots, filled and emptied through the core. Can only be removed when empty.");

            G("Storage Core in the world");
            E("core.hover.open", "Open");
            E("core.hover.deposit", "Deposit carried items");
            E("core.hover.chests", "{0} chests connected (radius {1} m)");
            E("core.msg.nochests", "No chests connected to this Storage Core");
            E("deposit.stored", "Stored {0} items ({1} stacks)");
            E("deposit.nothing", "Nothing to store");
            E("deposit.leftover", "{0} did not fit");

            G("Chests in the world (K / L keys)");
            E("chest.notconnected", "Not connected to Storage Core");
            E("chest.connected", "Connected to Storage Core");
            E("chest.connect", "Connect");
            E("chest.disconnect", "Disconnect");
            E("chest.tagged", "{0} chest");
            E("chest.nexttag", "Next tag");
            E("chest.remove", "Remove");
            E("chest.only", "Only: {0}");
            E("chest.categorytags", "Category tags");
            E("chest.setfilter", "Only accept what's inside / category tag");
            E("chest.msg.inuse", "That chest is in use by someone else");
            E("chest.msg.disconnected", "Chest disconnected from Storage Core");
            E("chest.msg.connected", "Chest connected to Storage Core");
            E("filter.msg.none", "This chest has no filter");
            E("filter.msg.removed", "Chest filter removed - it accepts anything again");
            E("filter.msg.set", "This chest now only accepts: {0}");
            E("filter.msg.sethint", "Press L again for category tags (Food, Armor, Smelter ...)");
            E("filter.msg.tag", "{0} chest: {1} go here first");
            E("filter.more", "+{0} more");
            E("tagdesc.Food", "food, meads and fish");
            E("tagdesc.Armor", "armor, capes and trinkets");
            E("tagdesc.Weapons", "weapons, shields and ammo");
            E("tagdesc.Materials", "materials");
            E("tagdesc.Smelter", "ores, scrap and coal for smelters and furnaces");
            E("tagdesc.Tools", "tools");
            E("tagdesc.Trophies", "trophies");
            E("tagdesc.Misc", "everything else");

            G("Categories (buttons and chest tags)");
            E("cat.All", "All");
            E("cat.Materials", "Materials");
            E("cat.Smelter", "Smelter");
            E("cat.Food", "Food");
            E("cat.Weapons", "Weapons");
            E("cat.Armor", "Armor");
            E("cat.Tools", "Tools");
            E("cat.Trophies", "Trophies");
            E("cat.Misc", "Misc");

            G("Rune Vaults");
            E("vault.tier", "Tier {0}");
            E("vault.slots", "{0}/{1} slots");
            E("vault.hover.info", "Vault info");
            E("vault.hover.upgrade", "Upgrade to {0}");
            E("vault.hover.nocore", "No Storage Core in range");
            E("vault.highest", "Highest tier");
            E("vault.free", "free");
            E("vault.next", "Tier {0} ({1} slots): {2}");
            E("vault.next.station", "needs {0} nearby");
            E("vault.mat.1", "Timber");
            E("vault.mat.2", "Bronze");
            E("vault.mat.3", "Iron");
            E("vault.mat.4", "Silver");
            E("vault.mat.5", "Black metal");
            E("vault.mat.6", "Eitr");
            E("vault.mat.7", "Flametal");
            E("vault.msg.emptyfirst", "Empty the Rune Vault first (E on the vault: Drop all items)");
            E("vault.msg.inuse", "The vault is in use by someone else right now - try again in a moment");
            E("vault.msg.empty", "The vault is already empty");
            E("vault.msg.dropcrates", "Dropped {0} items into {1} crates next to the vault");
            E("vault.msg.dropcrates.one", "Dropped {0} items into {1} crate next to the vault");
            E("vault.msg.dropground", "Dropped {0} items on the ground next to the vault");
            E("vault.msg.maxtier", "This vault already has the highest tier");
            E("vault.msg.nostation", "Upgrade station '{0}' not found (check VaultTiers)");
            E("vault.msg.needstation", "Needs a {0} near the vault");
            E("vault.msg.badcost", "The upgrade cost could not be read (check VaultTiers)");
            E("vault.msg.changed", "The vault was upgraded in the meantime");
            E("vault.msg.missing", "Missing: {0}");
            E("vault.msg.upgraded", "Rune Vault upgraded to tier {0} ({1} slots)");
            E("vault.msg.tiererror", "Storage Core: the VaultTiers setting has an error - the default vault tiers are used (see log)");

            G("Rune Vault window");
            E("vpanel.slots", "Slots: <b>{0} / {1}</b>   ({2} items)");
            E("vpanel.filter", "Filter: {0}");
            E("vpanel.filter.none", "none (accepts anything)");
            E("vpanel.disconnected", "Disconnected from the Storage Core (K on the vault)");
            E("vpanel.connected", "Connected to a Storage Core: take and store items in the core window.");
            E("vpanel.nocore", "No Storage Core in range - build one within its radius to use this vault.");
            E("vpanel.next", "Next: {0}");
            E("vpanel.removable", "Only removable when empty; gives back everything paid.");
            E("vpanel.drop", "Drop all items");
            E("vpanel.dropconfirm", "Click again to drop {0} items");

            G("Buttons and tabs");
            E("btn.upgrade", "Upgrade");
            E("btn.close", "Close");
            E("btn.theme", "Theme");
            E("btn.tidy", "Tidy chests");
            E("btn.moveintovaults", "Move into vaults");
            E("btn.depositall", "Deposit all");
            E("btn.refill", "Refill");
            E("btn.repairall", "Repair all");
            E("btn.craft", "Craft");
            E("btn.craftn", "Craft ({0})");
            E("btn.max", "Max");
            E("tab.storage", "Storage");
            E("tab.crafting", "Crafting");
            E("tab.upgrade", "Upgrade");
            E("tab.vaults", "Vaults");
            E("search.placeholder", "Click to search...  (right-click clears)");
            E("sort.label", "Sort: {0}");
            E("sort.Name", "Name");
            E("sort.Count", "Count");
            E("sort.Type", "Type");
            E("amount.placeholder", "Amount: stack");
            E("amount.prefix", "Amount: ");
            E("inv.title", "Your inventory");
            E("info.chests", "{0} chests • {1}/{2} slots");
            E("info.open", "{0} open by someone else");
            E("theme.0", "Valheim");
            E("theme.1", "Dark stone");
            E("theme.2", "Frost");
            E("theme.3", "Ember");
            E("theme.4", "Mistlands");

            G("Status line of the core window");
            E("status.windowsize", "Window size {0}%");
            E("status.nochests", "No chests in range. Build some chests near the core.");
            E("status.onemoment", "One moment...");
            E("status.busy", "{0} chests are in use by someone else right now");
            E("status.busy.one", "{0} chest is in use by someone else right now");
            E("status.colour", "Obelisk colour changed (everyone sees it)");
            E("status.theme", "Theme: {0}");
            E("status.language", "Language: {0}");
            E("status.tidy.none", "Chests are already tidy");
            E("status.tidy", "Tidied chests: moved {0} stacks, {1} slots freed");
            E("status.vaultglows", "The vault glows for 20 s");
            E("status.move.none", "Nothing to move: the vaults are full, or the chests' filters keep their items");
            E("status.move", "Moved {0} stacks into vaults – emptied chests (glowing for 20 s): {1}");
            E("status.move.one", "Moved {0} stack into vaults – emptied chests (glowing for 20 s): {1}");
            E("status.pinned", "Pinned {0}");
            E("status.unpinned", "Unpinned {0}");
            E("status.glowing", "{0}: {1} chests glowing for 20 s");
            E("status.glowing.one", "{0}: {1} chest glowing for 20 s");
            E("status.chestsbusy", "Those chests are in use by someone else right now - try again in a moment");
            E("status.invfull", "Your inventory is full");
            E("status.took", "Took {0}× {1}");
            E("status.kept", "{0} will be kept");
            E("status.notkept", "{0} is no longer kept");
            E("status.unequip", "Unequip the item first");
            E("status.noroom", "No room in the connected chests");
            E("status.storedpartial", "Stored {0}× {1} ({2} did not fit)");
            E("status.stored", "Stored {0}× {1}");
            E("status.refilled", "Refilled {0} stacks (+{1} items)");
            E("status.refilled.one", "Refilled {0} stack (+{1} items)");
            E("status.refill.none", "Nothing to refill (food, meads and ammo are already full or not in storage)");
            E("status.repaired", "Repaired {0} items");
            E("status.repaired.one", "Repaired {0} item");
            E("status.repaired.none", "Nothing repaired");
            E("status.repair.notneeded", "Nothing needs repairing");
            E("status.missing", "Missing materials");
            E("status.upgraded", "Upgraded {0} to quality {1}");
            E("status.upgradefailed", "Could not upgrade - materials missing");
            E("status.crafted", "Crafted {0}× {1}");
            E("status.craftfailed", "Could not craft - materials missing");

            G("Items, hover line and tooltip");
            E("item.quality", "quality {0}");
            E("item.qualityup", "quality {0} → {1}");
            E("badge.keep", "[KEEP]");
            E("badge.equipped", "[equipped]");
            E("hover.take.n", "Left: take {0}");
            E("hover.take.stack", "Left: take stack");
            E("hover.inchests", "in {0} chests");
            E("hover.inchests.one", "in {0} chest");
            E("hover.storage.keys", "Shift: all   Right: one   Ctrl: show chests   Alt: pin");
            E("hover.store.n", "Left: store {0}");
            E("hover.store", "Left: store");
            E("hover.togglekeep", "Right: toggle keep");
            E("tooltip.stored", "{0} stored in {1} chests");
            E("tooltip.stored.one", "{0} stored in {1} chest");

            G("Crafting, Upgrade and Vaults tabs");
            E("craft.nostations", "No crafting stations in range — only recipes that need no station are shown.");
            E("craft.stations", "Stations in range: {0}");
            E("craft.noupgrades", "nothing in your inventory can be upgraded here");
            E("craft.or", "or");
            E("craft.needslevel", "Needs {0} level {1}");
            E("craft.needsroof", "{0} needs a roof / fire");
            E("craft.fetching.place", "Taking the materials from the Storage Core chests - place again");
            E("craft.fetching.craft", "Taking the materials from the Storage Core chests - craft again");
            E("repair.cant", "can't be repaired");
            E("repair.nostation", "no station can repair");
            E("repair.needs", "needs {0}");
            E("repair.needslevel", "needs {0} level {1}");
            E("vaults.none", "No Rune Vaults in range - build some (Hammer → Crafting tab).");
            E("vaults.summary", "Vaults: {0} • {1}/{2} slots • other chests: {3}");
            E("vault.inrange", "{0} in range");
            E("vault.needsnear", "needs a {0} near it");
            E("vault.nexttier", "Next: Tier {0}");
            E("vault.hover.help", "Click: show it (glows 20 s)   •   Upgrade: materials from your inventory and the chests");

            G("Controls overlay (? button)");
            E("help.title", "Controls");
            E("help.close", "Click <color=#f2d173>?</color> again to close");
            E("help.hint", "Press <color=#f2d173>?</color> at the top for all controls");
            E("help.h.storage", "Storage (left side)");
            E("help.k.click", "Click item"); E("help.w.click", "take a stack (or the Amount)");
            E("help.k.shiftclick", "Shift + click item"); E("help.w.shiftclick", "take all");
            E("help.k.rightclick", "Right-click item"); E("help.w.rightclick", "take one");
            E("help.k.ctrlclick", "Ctrl + click item"); E("help.w.ctrlclick", "show its chests for 20 s");
            E("help.k.altclick", "Alt / middle-click item"); E("help.w.altclick", "pin it to the top");
            E("help.k.tidy", "Tidy chests"); E("help.w.tidy", "merge stacks, fill filtered chests");
            E("help.h.inv", "Your inventory (right side)");
            E("help.k.invclick", "Click your item"); E("help.w.invclick", "store it (or the Amount)");
            E("help.k.invright", "Right-click your item"); E("help.w.invright", "toggle <color=#5ad966>KEEP</color>");
            E("help.k.depositall", "Deposit all"); E("help.w.depositall", "store all but kept / hotbar / equipped");
            E("help.k.refill", "Refill"); E("help.w.refill", "top up food, meads and ammo");
            E("help.k.repair", "Repair all"); E("help.w.repair", "repair with the stations in range");
            E("help.h.craft", "Crafting and Upgrade tabs");
            E("help.k.craft", "Craft"); E("help.w.craft", "craft once");
            E("help.k.shiftcraft", "Shift + Craft"); E("help.w.shiftcraft", "craft 10");
            E("help.k.ctrlcraft", "Ctrl + Craft"); E("help.w.ctrlcraft", "craft as many as possible");
            E("help.h.amount", "Amount box");
            E("help.k.steps", "-5 -1 +1 +5"); E("help.w.steps", "change the Amount");
            E("help.k.holdshift", "Hold Shift"); E("help.w.holdshift", "buttons step by 10 / 50");
            E("help.k.rightbox", "Right-click the box"); E("help.w.rightbox", "clear it");
            E("help.h.world", "In the world");
            E("help.k.shifte", "Shift + E on the core"); E("help.w.shifte", "store everything, no window");
            E("help.k.k", "K on a chest"); E("help.w.k", "connect / disconnect it");
            E("help.k.l", "L on a chest"); E("help.w.l", "item filter, then category tags");
            E("help.k.shiftl", "Shift + L on a chest"); E("help.w.shiftl", "remove the filter");
            E("help.h.window", "Window");
            E("help.k.cats", "Category buttons"); E("help.w.cats", "filter storage and crafting");
            E("help.k.dots", "Colour dots (top)"); E("help.w.dots", "obelisk glow colour, for everyone");
            E("help.k.theme", "Theme"); E("help.w.theme", "change the window colours");
            E("help.k.lang", "Language button"); E("help.w.lang", "language of these texts");

            G("Safety check");
            E("safety.fixed", "Storage Core fixed an item count mismatch (see log)");

            G("Multiplayer");
            E("version.mismatch", "Storage Core version mismatch: {0} has {1}, you have {2}. Everyone needs the same version.");
            E("version.older", "an older version");
            E("version.server", "the server");
            E("version.player", "another player");

            _english = d;
            _order = order;
        }
    }
}
