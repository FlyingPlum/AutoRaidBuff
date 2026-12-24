using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.HealthSystem;

namespace AutoRaidBuff
{
    /// <summary>
    /// 通过游戏原生 ActiveHealthController 的公开未混淆方法施加 Buff：
    /// - DoExternalBuff(buffName, delay)：走原生 AddStackableEffect&lt;Stimulator&gt; 与 StoreValues，原生处理图标/时长/数值
    /// - TryDoExternalBuff(buffName)：原生自带“已有同名 Buff 则跳过”，用于定时续挂避免叠加
    /// </summary>
    internal sealed class BuffApplicator
    {
        private readonly RaidBuffConfig _config;
        private readonly HashSet<string> _warnedUnknown = new HashSet<string>(StringComparer.Ordinal);


        public BuffApplicator(RaidBuffConfig config)
        {
            _config = config;
        }

        public void ApplyInitial(Player player, IEnumerable<string> idsOrBuffs, Dictionary<string, ItemBuffInfo> byId, bool includeDebuffs)
        {
            if (!ValidatePlayer(player)) return;
            ApplyInternal(player, idsOrBuffs, byId, includeDebuffs, isInitial: true);
        }

        public void Maintain(Player player, IEnumerable<string> idsOrBuffs, Dictionary<string, ItemBuffInfo> byId, bool includeDebuffs)
        {
            if (!ValidatePlayer(player)) return;
            ApplyInternal(player, idsOrBuffs, byId, includeDebuffs, isInitial: false);
        }

        private void ApplyInternal(Player player, IEnumerable<string> idsOrBuffs, Dictionary<string, ItemBuffInfo> byId, bool includeDebuffs, bool isInitial)
        {
            ActiveHealthController hc = player.ActiveHealthController;
            int appliedCount = 0;
            int skippedCount = 0;

            foreach (string raw in idsOrBuffs ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;

                string buffName = ItemCatalog.ResolveBuffName(raw, byId);
                if (string.IsNullOrWhiteSpace(buffName))
                {
                    if (_warnedUnknown.Add(raw))
                        Plugin.LogWarning("未找到物品对应的 Buff 组名，已跳过: " + raw + "（若是纯内存 Mod 物品且不在服务端 items.json 中，请直接配置其 Buff 组名，如 BuffsAdrenaline）");
                    continue;
                }

                try
                {
                    // 首次施加与续挂都用 TryDoExternalBuff：原生检查同名 Stimulator 是否已存在，避免叠层与图标重复
                    hc.TryDoExternalBuff(buffName);

                    if (!includeDebuffs)
                        StripNegativeEffects(hc, buffName);

                    appliedCount++;
                    if (_config.VerboseLog)
                    {
                        string label = ItemCatalog.GetDisplayName(raw, byId);
                        Plugin.LogInfo(string.Format("{0} -> {1} ({2})", isInitial ? "已施加" : "续挂检查", label, buffName));
                    }
                }
                catch (Exception ex)
                {
                    if (_warnedUnknown.Add("ERR:" + raw))
                        Plugin.LogWarning("施加 Buff 失败: " + buffName + " 原因: " + ex.Message);
                }
            }

            if (isInitial || skippedCount > 0 || _config.VerboseLog)
            {
                Plugin.LogInfo(string.Format("本次{0}处理 {1} 项 Buff（物品/组名清单数 {2}）。", isInitial ? "进战局施加" : "续挂检查", appliedCount, idsOrBuffs?.Count() ?? 0));
            }
        }

        /// <summary>
        /// 关闭“包含负面效果”时：对刚挂上的该组 Stimulator，仅保留 IsBuff 为 true 的条目。
        /// </summary>
        private static readonly FieldInfo StimulatorBuffsField =
            typeof(ActiveHealthController.Stimulator).GetField("_activeBuffs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private void StripNegativeEffects(ActiveHealthController hc, string buffName)
        {
            try
            {
                IEnumerable<ActiveHealthController.Stimulator> stimulators = hc.FindActiveEffects<ActiveHealthController.Stimulator>(EBodyPart.Head);
                if (stimulators == null || StimulatorBuffsField == null) return;

                foreach (ActiveHealthController.Stimulator st in stimulators)
                {
                    if (st == null || st.Name != buffName) continue;
                    Array arr = StimulatorBuffsField.GetValue(st) as Array;
                    if (arr == null || arr.Length == 0) continue;

                    var keep = new List<object>();
                    foreach (object b in arr)
                    {
                        if (b != null && IsPositiveBuff(b)) keep.Add(b);
                    }

                    if (keep.Count != arr.Length)
                    {
                        Array newArr = Array.CreateInstance(arr.GetType().GetElementType(), keep.Count);
                        for (int i = 0; i < keep.Count; i++) newArr.SetValue(keep[i], i);
                        StimulatorBuffsField.SetValue(st, newArr);
                    }
                }
            }
            catch (Exception ex)
            {
                if (_config.VerboseLog)
                    Plugin.LogWarning("过滤负面效果时跳过 (" + buffName + "): " + ex.Message);
            }
        }

        private static bool IsPositiveBuff(object b)
        {
            try
            {
                PropertyInfo settingsProp = b.GetType().GetProperty("Settings", BindingFlags.Instance | BindingFlags.Public);
                object settings = settingsProp != null ? settingsProp.GetValue(b, null) : null;
                if (settings == null) return false;
                PropertyInfo isBuffProp = settings.GetType().GetProperty("IsBuff", BindingFlags.Instance | BindingFlags.Public);
                if (isBuffProp != null) return (bool)isBuffProp.GetValue(settings, null);
            }
            catch { }
            return true;
        }

        private static bool ValidatePlayer(Player player)
        {
            if (player == null || player.ActiveHealthController == null) return false;
            try
            {
                // IsAlive 为 BaseHealthController<T> 公开 bool 属性（已在本机 Cecil 核实）
                return player.ActiveHealthController.IsAlive;
            }
            catch
            {
                return true;
            }
        }
    }
}
