using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;

namespace StorageCore
{
    /// <summary>A per-character set of item types, saved to BepInEx/config/StorageCore/.</summary>
    internal class ItemList
    {
        private readonly string _prefix;
        private readonly string _header;
        private readonly HashSet<string> _items = new HashSet<string>();
        private string _loadedFor;

        private static string Dir => Path.Combine(Paths.ConfigPath, "StorageCore");

        public ItemList(string prefix, string header)
        {
            _prefix = prefix;
            _header = header;
        }

        public static void Init()
        {
            try { Directory.CreateDirectory(Dir); } catch { }
        }

        // The storage grid asks for every item on every refresh: the file key is worked out once per character.
        private static PlayerProfile _keyProfile;
        private static string _key;

        private static string CharacterKey()
        {
            PlayerProfile profile = null;
            try { profile = Game.instance != null ? Game.instance.GetPlayerProfile() : null; }
            catch { }
            if (_key != null && ReferenceEquals(profile, _keyProfile)) return _key;
            string name = "default";
            try { if (profile != null) name = profile.GetName(); }
            catch { }
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            _keyProfile = profile;
            _key = name;
            return name;
        }

        private string FilePath(string key) => Path.Combine(Dir, $"{_prefix}_{key}.txt");

        private void EnsureLoaded()
        {
            string key = CharacterKey();
            if (key == _loadedFor) return;
            _loadedFor = key;
            _items.Clear();
            try
            {
                string path = FilePath(key);
                if (File.Exists(path))
                    foreach (var line in File.ReadAllLines(path))
                    {
                        var s = line.Trim();
                        if (s.Length > 0 && !s.StartsWith("#")) _items.Add(s);
                    }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Could not read {_prefix} list: {e.Message}"); }
        }

        private void Save()
        {
            try
            {
                var lines = new List<string> { "# " + _header + " (one item token per line)." };
                lines.AddRange(_items.OrderBy(s => s));
                File.WriteAllLines(FilePath(_loadedFor ?? CharacterKey()), lines.ToArray());
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Could not save {_prefix} list: {e.Message}"); }
        }

        public bool Contains(ItemDrop.ItemData item)
        {
            if (item == null) return false;
            EnsureLoaded();
            return _items.Contains(item.m_shared.m_name);
        }

        public bool Toggle(ItemDrop.ItemData item)
        {
            if (item == null) return false;
            EnsureLoaded();
            bool now;
            if (_items.Remove(item.m_shared.m_name)) now = false;
            else { _items.Add(item.m_shared.m_name); now = true; }
            Save();
            return now;
        }
    }

    /// <summary>Items that are never deposited.</summary>
    internal static class KeepList
    {
        private static readonly ItemList List = new ItemList("keeplist", "Items listed here are never deposited by the Storage Core");
        public static void Init() => ItemList.Init();
        public static bool Contains(ItemDrop.ItemData item) => List.Contains(item);
        public static bool Toggle(ItemDrop.ItemData item) => List.Toggle(item);
    }

    /// <summary>Items pinned to the top of the storage grid.</summary>
    internal static class PinList
    {
        private static readonly ItemList List = new ItemList("pinned", "Items pinned to the top of the Storage Core window");
        public static bool Contains(ItemDrop.ItemData item) => List.Contains(item);
        public static bool Toggle(ItemDrop.ItemData item) => List.Toggle(item);
    }
}
