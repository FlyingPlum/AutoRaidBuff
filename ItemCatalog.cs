using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AutoRaidBuff
{
    internal sealed class ItemBuffInfo
    {
        public string Id { get; set; }
        public string AliasId { get; set; }
        public string DisplayName { get; set; }
        public string BuffName { get; set; }
        public string Category { get; set; }
    }

    /// <summary>
    /// 读取带 Buff 的物品目录，来源按优先级合并：
    /// 1. EternalCycleServer 的合并物品导出（exportitem.json + exportlocale.json + exportidmap.json）——已含 Mod 合并后的真实模板 ID 与中文名
    /// 2. 原版 SPT_Data 物品库（templates/items.json + locales/global/ch.json、en.json）
    /// 3. user/mods 下各 Mod 自己的物品 JSON / JSONC 文件（识别 _props.StimulatorBuffs 非空的对象）
    /// </summary>
    internal static class ItemCatalog
    {
        // 内置兜底映射（当磁盘 JSON 全部不可访问时使用；Buff 组名均已在本机 items.json 核实）
        private static readonly Dictionary<string, string> FallbackBuffs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "5c10c8fd86f7743d7d706df3", "BuffsAdrenaline" },     // Adrenaline 肾上腺素
            { "5ed5160a87bb8443d10680b5", "Buffs_Meldonin" },      // Meldonin 美尔多宁
            { "5ed515f6915ec335206e4152", "Buffs_AHF1M" },         // AHF1-M
            { "5ed5166ad380ab312177c100", "Buffs_Obdolbos" }       // Obdolbos
        };

        public static string DatabaseRoot { get; private set; }

        public static List<ItemBuffInfo> Load(List<string> logMessages)
        {
            DatabaseRoot = LocateDatabaseRoot();
            string sptRuntimeRoot = LocateSptRuntimeRoot(DatabaseRoot);

            List<ItemBuffInfo> result = new List<ItemBuffInfo>();
            HashSet<string> seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 读取 ID 映射表（Mod 中文逻辑 ID -> 真实模板 ID）
            Dictionary<string, string> idMap = LoadModIdMap(sptRuntimeRoot, logMessages);

            // 读取本地化名表（按优先级查找）
            JObject exportLocale = LoadOptionalJson(Path.Combine(sptRuntimeRoot ?? "", "user", "mods", "EternalCycleServer", "exportlocale.json"));
            JObject chLocale = DatabaseRoot != null ? LoadOptionalJson(Path.Combine(DatabaseRoot, "locales", "global", "ch.json")) : null;
            JObject enLocale = DatabaseRoot != null ? LoadOptionalJson(Path.Combine(DatabaseRoot, "locales", "global", "en.json")) : null;

            // 1) 优先：永恒时序合并物品导出（包含 Mod 合并后的真实模板 ID）
            string exportItemPath = sptRuntimeRoot != null
                ? Path.Combine(sptRuntimeRoot, "user", "mods", "EternalCycleServer", "exportitem.json")
                : null;
            if (!string.IsNullOrEmpty(exportItemPath) && File.Exists(exportItemPath))
            {
                JObject exportItems = SafeParseJObject(File.ReadAllText(exportItemPath));
                int added = 0;
                if (exportItems != null)
                {
                    foreach (KeyValuePair<string, JToken> prop in exportItems)
                    {
                        string id = prop.Key;
                        JObject item = prop.Value as JObject;
                        JObject props = item?["_props"] as JObject;
                        if (props == null) continue;
                        string stim = props.Value<string>("StimulatorBuffs");
                        if (string.IsNullOrWhiteSpace(stim)) continue;
                        if (!seenIds.Add(id)) continue;

                        string name = FirstNonEmpty(
                            GetLocaleString(exportLocale, id, "Name"),
                            GetLocaleString(exportLocale, id, "ShortName"),
                            GetLocaleString(chLocale, id, "Name"),
                            props.Value<string>("Name"),
                            props.Value<string>("ShortName"),
                            item.Value<string>("_name"),
                            id);

                        result.Add(new ItemBuffInfo
                        {
                            Id = id,
                            DisplayName = name,
                            BuffName = stim,
                            Category = GuessCategory(stim, item.Value<string>("_name") ?? name)
                        });
                        added++;
                    }
                }
                logMessages?.Add("已从合并物品导出加载 " + added + " 个带 Buff 的物品（含 Mod 合并物品）。");
            }

            // 2) 原版数据库 items.json 作为补充（若不存在合并导出，这就是主来源）
            if (DatabaseRoot != null)
            {
                string itemsPath = Path.Combine(DatabaseRoot, "templates", "items.json");
                JObject itemsObj = SafeParseJObject(File.Exists(itemsPath) ? File.ReadAllText(itemsPath) : null);
                int added = 0;
                if (itemsObj != null)
                {
                    foreach (KeyValuePair<string, JToken> prop in itemsObj)
                    {
                        string id = prop.Key;
                        if (seenIds.Contains(id)) continue;
                        JObject item = prop.Value as JObject;
                        JObject props = item?["_props"] as JObject;
                        if (props == null) continue;
                        string stim = props.Value<string>("StimulatorBuffs");
                        if (string.IsNullOrWhiteSpace(stim)) continue;
                        seenIds.Add(id);

                        string name = FirstNonEmpty(
                            GetLocaleString(chLocale, id, "Name"),
                            GetLocaleString(chLocale, id, "ShortName"),
                            GetLocaleString(enLocale, id, "Name"),
                            props.Value<string>("Name"),
                            props.Value<string>("ShortName"),
                            item.Value<string>("_name"),
                            id);

                        result.Add(new ItemBuffInfo
                        {
                            Id = id,
                            DisplayName = name,
                            BuffName = stim,
                            Category = GuessCategory(stim, item.Value<string>("_name") ?? name)
                        });
                        added++;
                    }
                }
                if (added > 0) logMessages?.Add("已从原版数据库补充 " + added + " 个带 Buff 的物品。");
            }

            // 3) user/mods 下各 Mod 自己的物品文件（文件名含 item 的 json/jsonc）
            if (sptRuntimeRoot != null)
            {
                int modAdded = ScanModItemFiles(sptRuntimeRoot, idMap, exportLocale, chLocale, enLocale, seenIds, result);
                if (modAdded > 0) logMessages?.Add("从 user/mods 物品文件额外扫描并新增 " + modAdded + " 个 Mod 带 Buff 物品。");
            }

            if (result.Count == 0)
            {
                logMessages?.Add("未能从磁盘读取到物品数据库，启用内置兜底映射（含常用针剂）。");
                foreach (KeyValuePair<string, string> kv in FallbackBuffs)
                {
                    result.Add(new ItemBuffInfo
                    {
                        Id = kv.Key,
                        DisplayName = kv.Value + " (内置映射)",
                        BuffName = kv.Value,
                        Category = "内置映射"
                    });
                }
            }

            return result.OrderBy(x => x.Category, StringComparer.CurrentCulture).ThenBy(x => x.DisplayName, StringComparer.CurrentCulture).ToList();
        }

        private static int ScanModItemFiles(
            string sptRuntimeRoot,
            Dictionary<string, string> idMap,
            JObject exportLocale,
            JObject chLocale,
            JObject enLocale,
            HashSet<string> seenIds,
            List<ItemBuffInfo> result)
        {
            int added = 0;
            string modsDir = Path.Combine(sptRuntimeRoot, "user", "mods");
            if (!Directory.Exists(modsDir)) return 0;

            string[] files;
            try
            {
                // 文件名含 item 的 json / jsonc 文件（覆盖 items_normal.json、items_xxx.json 等常见命名）
                files = Directory.EnumerateFiles(modsDir, "*item*.json*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jsonc", StringComparison.OrdinalIgnoreCase))
                    .Where(f => f.Replace('/', '\\').IndexOf("\\obj\\", StringComparison.OrdinalIgnoreCase) < 0)
                    .Where(f => !Path.GetFileName(f).Equals("exportitem.json", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
            }
            catch (Exception)
            {
                return 0;
            }

            foreach (string file in files)
            {
                JObject obj = SafeParseJObject(TryReadAllText(file));
                if (obj == null) continue;

                // 支持两种结构：A. 顶层字典 { id: item }；B. 顶层单个物品对象 { "_id": ..., "_props": {...} }
                var candidates = new List<KeyValuePair<string, JObject>>();
                if (obj["_props"] is JObject)
                {
                    candidates.Add(new KeyValuePair<string, JObject>(obj.Value<string>("_id") ?? Path.GetFileNameWithoutExtension(file), obj));
                }
                else
                {
                    foreach (KeyValuePair<string, JToken> p in obj)
                    {
                        if (p.Value is JObject jo) candidates.Add(new KeyValuePair<string, JObject>(p.Key, jo));
                    }
                }

                foreach (KeyValuePair<string, JObject> kv in candidates)
                {
                    string key = kv.Key;
                    JObject item = kv.Value;
                    if (!(item["_props"] is JObject props)) continue;
                    string stim = props.Value<string>("StimulatorBuffs");
                    if (string.IsNullOrWhiteSpace(stim)) continue; // 只认 _props.StimulatorBuffs 非空的物品模板，避免误读任务/配置

                    string logicalId = item.Value<string>("_id") ?? key;
                    string realId = ResolveRealId(logicalId, idMap);
                    string alias = (!string.Equals(realId, logicalId, StringComparison.OrdinalIgnoreCase) || IsNonAscii(logicalId))
                        ? logicalId : null;

                    // 已存在（例如合并导出里已收录）：补上中文别名映射即可，不重复建菜单项
                    ItemBuffInfo existing = result.FirstOrDefault(x => string.Equals(x.Id, realId, StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                    {
                        if (!string.IsNullOrEmpty(alias) && string.IsNullOrEmpty(existing.AliasId))
                            existing.AliasId = alias;
                        continue;
                    }

                    if (!seenIds.Add(realId)) continue;

                    JObject custom = item["_customprops"] as JObject;
                    string name = FirstNonEmpty(
                        custom?.Value<string>("Name"),
                        custom?.Value<string>("ShortName"),
                        GetLocaleString(exportLocale, realId, "Name"),
                        GetLocaleString(chLocale, realId, "Name"),
                        props.Value<string>("Name"),
                        item.Value<string>("_name"),
                        key);

                    result.Add(new ItemBuffInfo
                    {
                        Id = realId,
                        AliasId = alias,
                        DisplayName = name,
                        BuffName = stim,
                        Category = "Mod自定义物品"
                    });
                    added++;
                }
            }

            return added;
        }

        private static Dictionary<string, string> LoadModIdMap(string sptRuntimeRoot, List<string> logMessages)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(sptRuntimeRoot)) return map;
            string mapPath = Path.Combine(sptRuntimeRoot, "user", "mods", "EternalCycleServer", "exportidmap.json");
            JObject obj = SafeParseJObject(TryReadAllText(mapPath));
            if (obj == null) return map;

            foreach (KeyValuePair<string, JToken> p in obj)
            {
                string v = p.Value?.ToString();
                if (!string.IsNullOrWhiteSpace(v)) map[p.Key] = v.Trim();
            }
            return map;
        }

        private static string ResolveRealId(string logicalId, Dictionary<string, string> idMap)
        {
            if (string.IsNullOrWhiteSpace(logicalId)) return logicalId;
            if (idMap != null && idMap.TryGetValue(logicalId, out string mapped) && !string.IsNullOrWhiteSpace(mapped))
                return mapped;
            return logicalId;
        }

        public static string ResolveBuffName(string idOrBuffName, Dictionary<string, ItemBuffInfo> byId)
        {
            if (string.IsNullOrWhiteSpace(idOrBuffName)) return null;
            string key = idOrBuffName.Trim();

            if (byId != null && byId.TryGetValue(key, out ItemBuffInfo info))
                return info.BuffName;

            // 兼容直接写 Buff 组名（如 BuffsAdrenaline、Buffs_VHI0E001C）
            if (key.StartsWith("Buffs", StringComparison.Ordinal)) return key;

            if (FallbackBuffs.TryGetValue(key, out string fb)) return fb;
            return null;
        }

        public static string GetDisplayName(string idOrBuffName, Dictionary<string, ItemBuffInfo> byId)
        {
            if (byId != null && byId.TryGetValue(idOrBuffName, out ItemBuffInfo info))
                return info.DisplayName;
            if (FallbackBuffs.ContainsKey(idOrBuffName)) return FallbackBuffs[idOrBuffName];
            return idOrBuffName;
        }

        // ---------- 工具方法 ----------

        private static string LocateSptRuntimeRoot(string databaseRoot)
        {
            // 由 databaseRoot 推 SPT_Runtime 根
            if (!string.IsNullOrEmpty(databaseRoot))
            {
                // databaseRoot 形如 ...\SPT_Runtime\SPT_Data\database
                string sptDataDir = Directory.GetParent(databaseRoot)?.FullName;
                string rtRoot = sptDataDir != null ? Directory.GetParent(sptDataDir)?.FullName : null;
                if (!string.IsNullOrEmpty(rtRoot) && Directory.Exists(Path.Combine(rtRoot, "user", "mods")))
                    return rtRoot;
            }

            // 直接全盘常见位置查找（游戏根目录 \ SPT_Runtime）
            string cwd = SafeFullPath(Directory.GetCurrentDirectory());
            string cand = Path.Combine(cwd, "SPT_Runtime");
            if (Directory.Exists(Path.Combine(cwd ?? "", "user", "mods"))) return cwd;
            if (Directory.Exists(cand)) return cand;

            // 从 dll 目录向上找 user\mods 所在的 SPT_Runtime
            string dir = Path.GetDirectoryName(typeof(ItemCatalog).Assembly.Location);
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "SPT_Runtime", "user", "mods")))
                    return Path.Combine(dir, "SPT_Runtime");
                if (Directory.Exists(Path.Combine(dir, "user", "mods")) && File.Exists(Path.Combine(dir, "SPT.Server.dll")))
                    return dir;
                DirectoryInfo p = Directory.GetParent(dir);
                dir = p?.FullName;
            }
            return null;
        }

        private static string LocateDatabaseRoot()
        {
            string cwd = SafeFullPath(Directory.GetCurrentDirectory());
            string found = TryFindSptDatabase(cwd);
            if (found != null) return found;

            string asmDir = Path.GetDirectoryName(typeof(ItemCatalog).Assembly.Location);
            string dir = asmDir;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                found = TryFindSptDatabase(dir);
                if (found != null) return found;
                DirectoryInfo parent = Directory.GetParent(dir);
                dir = parent?.FullName;
            }
            return null;
        }

        private static string TryFindSptDatabase(string baseDir)
        {
            if (string.IsNullOrEmpty(baseDir)) return null;
            string candidate = Path.Combine(baseDir, "SPT_Runtime", "SPT_Data", "database", "templates", "items.json");
            if (File.Exists(candidate)) return Path.Combine(baseDir, "SPT_Runtime", "SPT_Data", "database");

            string selfItems = Path.Combine(baseDir, "templates", "items.json");
            if (File.Exists(selfItems)) return baseDir;
            return null;
        }

        private static string SafeFullPath(string p)
        {
            try { return Path.GetFullPath(p); } catch { return p; }
        }

        private static JObject SafeParseJObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JObject.Parse(json); }
            catch { return null; }
        }

        private static JObject LoadOptionalJson(string path)
        {
            return SafeParseJObject(TryReadAllText(path));
        }

        private static string TryReadAllText(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                return File.ReadAllText(path);
            }
            catch
            {
                return null;
            }
        }

        private static string GetLocaleString(JObject obj, string id, string suffix)
        {
            if (obj == null || string.IsNullOrEmpty(id)) return null;
            JToken token = obj[id + " " + suffix];
            return token != null ? token.ToString() : null;
        }

        private static string FirstNonEmpty(params string[] values)
        {
            foreach (string v in values)
            {
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            return "未命名物品";
        }

        private static bool IsNonAscii(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s) if (c > 127) return true;
            return false;
        }

        private static string GuessCategory(string buffGroup, string rawName)
        {
            string s = (buffGroup + " " + (rawName ?? "")).ToLowerInvariant();
            if (s.Contains("food") || s.Contains("drink") || s.Contains("juice") || s.Contains("milk") || s.Contains("water") || s.Contains("coffee"))
                return "食物饮料";
            if (s.Contains("med") || s.Contains("painkiller") || s.Contains("bandage") || s.Contains("morphine") || s.Contains("salewa") || s.Contains("splint") || s.Contains("grizzly"))
                return "药品医疗";
            return "针剂与强化剂";
        }
    }
}
