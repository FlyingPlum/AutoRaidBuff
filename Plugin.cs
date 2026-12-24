using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using EFT;
using UnityEngine;

namespace AutoRaidBuff
{
    [BepInPlugin("com.flyingplum.autoraidbuff", "AutoRaidBuff", "1.0.1")]
    public class Plugin : BaseUnityPlugin
    {
        private static ManualLogSource _logger;

        private RaidBuffConfig _config;
        private BuffApplicator _applicator;
        private RaidWatcher _watcher;
        private ConfigMenuItemPicker _itemPicker;
        private Dictionary<string, ItemBuffInfo> _byId = new Dictionary<string, ItemBuffInfo>(StringComparer.OrdinalIgnoreCase);

        private float _refreshTimer = 30f;

        public static void LogInfo(string msg) { _logger?.LogInfo("[AutoRaidBuff] " + msg); }
        public static void LogWarning(string msg) { _logger?.LogWarning("[AutoRaidBuff] " + msg); }
        public static void LogError(string msg) { _logger?.LogError("[AutoRaidBuff] " + msg); }

        private void Awake()
        {
            _logger = Logger;

            // 1. 初始化 BepInEx 原生配置（保存位置：BepInEx\config\com.flyingplum.autoraidbuff.cfg）
            _config = new RaidBuffConfig(Config);
            _applicator = new BuffApplicator(_config);

            // 2. 同步加载物品目录并立即注册菜单勾选项（不开后台线程，确保一加载菜单就齐全）
            List<ItemBuffInfo> catalog;
            try
            {
                var logs = new List<string>();
                catalog = ItemCatalog.Load(logs);
                foreach (string m in logs) LogInfo(m);
            }
            catch (Exception ex)
            {
                LogError("加载物品目录异常（将使用内置兜底物品）: " + ex);
                catalog = new List<ItemBuffInfo>();
            }

            _byId = new Dictionary<string, ItemBuffInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (ItemBuffInfo info in catalog)
            {
                _byId[info.Id] = info;
                if (!string.IsNullOrWhiteSpace(info.AliasId)) _byId[info.AliasId] = info;
            }

            _itemPicker = new ConfigMenuItemPicker(Config);
            try
            {
                _itemPicker.Build(catalog);
                LogInfo("物品配置菜单已同步生成 " + _itemPicker.EntryCount + " 个勾选项。" +
                        "配置文件位于 BepInEx\\config\\com.flyingplum.autoraidbuff.cfg。按 F1 打开配置菜单，选择 [AutoRaidBuff]，在“物品勾选 - ...”分组中勾选物品。");
            }
            catch (Exception ex)
            {
                LogError("生成物品配置菜单失败: " + ex);
            }

            // 3. 启动战局监听器
            _watcher = new RaidWatcher(_config, OnApplyInRaid);
            _refreshTimer = _config.RefreshIntervalSeconds;
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            _watcher.Tick(dt);

            // 持续保持（续挂检查）
            if (_config != null && _config.Enabled && _config.KeepActive && _watcher.RaidApplied && _watcher.CurrentPlayer != null)
            {
                _refreshTimer -= dt;
                if (_refreshTimer <= 0f)
                {
                    _refreshTimer = _config.RefreshIntervalSeconds;
                    try
                    {
                        List<string> items = _itemPicker.GetEffectiveItems(_config.GetManualExtraIds());
                        _applicator.Maintain(_watcher.CurrentPlayer, items, _byId, _config.IncludeDebuffs);
                    }
                    catch (Exception ex)
                    {
                        LogWarning("KeepActive 续挂异常: " + ex.Message);
                    }
                }
            }
            else
            {
                _refreshTimer = _config?.RefreshIntervalSeconds ?? 30f;
            }
        }

        private void OnApplyInRaid(Player player)
        {
            if (_config == null || !_config.Enabled) return;
            List<string> items = _itemPicker.GetEffectiveItems(_config.GetManualExtraIds());

            _refreshTimer = _config.RefreshIntervalSeconds;
            _applicator.ApplyInitial(player, items, _byId, _config.IncludeDebuffs);

            if (items.Count == 0)
            {
                LogWarning("当前未勾选任何物品且手动追加为空，本局未施加 Buff。" +
                           "请按 F1 打开 BepInEx 配置菜单 -> 左侧选 AutoRaidBuff -> 展开右侧“物品勾选 - ...”分组勾选物品；若找不到分组请确认已替换最新 dll 并完全重启了游戏。");
            }
        }
    }
}
