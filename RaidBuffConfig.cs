using System;
using System.Collections.Generic;
using BepInEx.Configuration;

namespace AutoRaidBuff
{
    /// <summary>
    /// 全部配置统一使用 BepInEx Config.Bind。
    /// 自动持久化到 BepInEx\config\com.flyingplum.autoraidbuff.cfg（不再在 dll 目录单独生成 json）。
    /// 所有读取均实时取 ConfigEntry.Value，改菜单或改 cfg 文件都一致生效。
    /// </summary>
    internal sealed class RaidBuffConfig
    {
        public ConfigEntry<bool> EnabledEntry { get; }
        public ConfigEntry<bool> KeepActiveEntry { get; }
        public ConfigEntry<float> RefreshIntervalEntry { get; }
        public ConfigEntry<bool> IncludeDebuffsEntry { get; }
        public ConfigEntry<float> ApplyDelayEntry { get; }
        public ConfigEntry<bool> VerboseLogEntry { get; }
        public ConfigEntry<string> ManualItemsEntry { get; }

        public bool Enabled => EnabledEntry.Value;
        public bool KeepActive => KeepActiveEntry.Value;
        public float RefreshIntervalSeconds => Math.Max(1f, RefreshIntervalEntry.Value);
        public bool IncludeDebuffs => IncludeDebuffsEntry.Value;
        public float ApplyDelaySeconds => Math.Max(0f, ApplyDelayEntry.Value);
        public bool VerboseLog => VerboseLogEntry.Value;

        public RaidBuffConfig(ConfigFile configFile)
        {
            EnabledEntry = configFile.Bind("通用设置", "启用Mod", true,
                new ConfigDescription("是否启用进战局自动施加 Buff。关闭后进入战局不再自动加 Buff。"));
            KeepActiveEntry = configFile.Bind("通用设置", "持续保持Buff", true,
                new ConfigDescription("开启后按下方间隔自动补挂（游戏自带同名去重，不会叠加），让 Buff 整局有效。关闭则只按原生时长生效一次。"));
            RefreshIntervalEntry = configFile.Bind("通用设置", "续挂检查间隔(秒)", 30f,
                new ConfigDescription("持续保持开启时，每隔多少秒检查一次 Buff 是否还在。"));
            IncludeDebuffsEntry = configFile.Bind("通用设置", "包含负面效果", true,
                new ConfigDescription("开启：保留物品原版完整效果（含延迟副作用）。关闭：尝试仅保留正向增益 Buff。"));
            ApplyDelayEntry = configFile.Bind("通用设置", "进战局延迟施加(秒)", 5f,
                new ConfigDescription("进入战局检测到本地玩家后，等多少秒再施加 Buff（给游戏初始化留时间）。"));
            VerboseLogEntry = configFile.Bind("高级设置", "输出详细日志", false,
                new ConfigDescription("开启后在 BepInEx 日志（LogOutput.log）里打印每次施加明细。"));
            ManualItemsEntry = configFile.Bind("高级设置", "手动追加物品(逗号分隔)", "",
                new ConfigDescription("手动按模板 ID 或 Buff 组名追加（英文逗号分隔）。会与下方物品勾选项合并生效。物品勾选在“物品勾选”各分组里。"));
        }

        /// <summary>解析手动追加文本框（逗号分隔），返回额外 ID / Buff 组名。</summary>
        public IEnumerable<string> GetManualExtraIds()
        {
            string csv = ManualItemsEntry.Value;
            if (string.IsNullOrWhiteSpace(csv)) yield break;
            string[] parts = csv.Split(',');
            foreach (string raw in parts)
            {
                string s = raw?.Trim();
                if (!string.IsNullOrEmpty(s)) yield return s;
            }
        }

        public void Dispose() { }
    }
}
