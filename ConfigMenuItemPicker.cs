using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;

namespace AutoRaidBuff
{
    /// <summary>
    /// 在 BepInEx 配置菜单中同步注册物品勾选项。
    /// 所有勾选状态保存在 BepInEx\config\com.flyingplum.autoraidbuff.cfg 中。
    /// 注意：BepInEx 禁止 Section/Key 包含 = 、引号、单引号、反斜杠、[ ] 、换行、制表符，
    /// 因此必须对 Key 与 Section 做非法字符清洗。
    /// </summary>
    internal sealed class ConfigMenuItemPicker
    {
        private readonly ConfigFile _configFile;
        private readonly List<ItemEntry> _items = new List<ItemEntry>();
        private int _bindFailures;

        public int EntryCount => _items.Count;
        public int BindFailureCount => _bindFailures;
        public bool IsBuilt => _items.Count > 0;

        public ConfigMenuItemPicker(ConfigFile configFile)
        {
            _configFile = configFile;
        }

        /// <summary>在插件 Awake 中同步调用，保证菜单打开时所有物品勾选项已存在。</summary>
        public void Build(IEnumerable<ItemBuffInfo> catalog)
        {
            var usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ItemEntry existing in _items)
                usedKeys.Add(existing.SectionKey);

            foreach (ItemBuffInfo info in catalog)
            {
                try
                {
                    string section = CleanToken("物品勾选-" + SafeCategory(info.Category));
                    string key = CleanToken(info.DisplayName) + " (" + CleanToken(info.Id) + ")";

                    // 极少数清洗后仍重名的情况兜底追加序号
                    string originalKey = key;
                    int suffix = 1;
                    while (!usedKeys.Add(section + "|" + key))
                    {
                        key = originalKey + " 序号" + (suffix++).ToString();
                    }

                    string desc = string.Format("勾选加入自动 Buff 清单。\n物品模板 ID: {0}\nBuff 组名: {1}", info.Id, info.BuffName);

                    ConfigEntry<bool> entry = _configFile.Bind(section, key, false, new ConfigDescription(desc));
                    _items.Add(new ItemEntry(info.Id, section + "|" + key, entry));
                }
                catch (Exception ex)
                {
                    _bindFailures++;
                    Plugin.LogWarning("某物品配置项绑定失败(已跳过，不影响其他物品): " + info.DisplayName + " -> " + ex.Message);
                }
            }
        }

        /// <summary>合并“勾选为 true 的物品”与“手动追加文本框中的物品”。</summary>
        public List<string> GetEffectiveItems(IEnumerable<string> manualExtra)
        {
            List<string> result = new List<string>();
            foreach (ItemEntry item in _items)
            {
                if (item.Entry != null && item.Entry.Value)
                    result.Add(item.ItemId);
            }

            if (manualExtra != null)
            {
                foreach (string id in manualExtra)
                {
                    if (!string.IsNullOrWhiteSpace(id) && !result.Contains(id, StringComparer.OrdinalIgnoreCase))
                        result.Add(id.Trim());
                }
            }
            return result;
        }

        private static string SafeCategory(string category)
        {
            if (string.IsNullOrWhiteSpace(category)) return "其他";
            return category.Trim();
        }

        /// <summary>清洗 BepInEx ConfigDefinition 不允许的字符。</summary>
        private static string CleanToken(string s)
        {
            if (string.IsNullOrEmpty(s)) return "未命名";
            var chars = s.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (c == '=' || c == '"' || c == '\'' || c == '\\' || c == '[' || c == ']' ||
                    c == '\n' || c == '\r' || c == '\t' || c == '/' || char.IsControl(c))
                {
                    chars[i] = ' ';
                }
            }
            string result = new string(chars).Trim();
            while (result.Contains("  ")) result = result.Replace("  ", " ");
            return string.IsNullOrWhiteSpace(result) ? "物品" : result;
        }

        private sealed class ItemEntry
        {
            public readonly string ItemId;
            public readonly string SectionKey;
            public readonly ConfigEntry<bool> Entry;

            public ItemEntry(string itemId, string sectionKey, ConfigEntry<bool> entry)
            {
                ItemId = itemId;
                SectionKey = sectionKey;
                Entry = entry;
            }
        }
    }
}
