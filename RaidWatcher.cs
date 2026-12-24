using System;
using EFT;
using UnityEngine;

namespace AutoRaidBuff
{
    /// <summary>
    /// 战局检测：每约 0.5 秒检查一次当前 GameWorld 与本地玩家。
    /// 以本地玩家实例引用变化判断新战局，延迟 ApplyDelaySeconds 后每局只触发一次。
    /// 不依赖任何混淆方法名（GameWorld.MainPlayer 与 Player.IsYourPlayer 均已在本机确认公开）。
    /// </summary>
    internal sealed class RaidWatcher
    {
        private readonly RaidBuffConfig _config;
        private readonly Action<Player> _onApply;

        private float _pollTimer;
        private GameWorld _cachedWorld;
        private Player _lastPlayer;
        private bool _appliedThisRaid;
        private float _elapsedSinceDetected;

        public Player CurrentPlayer { get; private set; }
        public bool RaidApplied => _appliedThisRaid;

        public RaidWatcher(RaidBuffConfig config, Action<Player> onApply)
        {
            _config = config;
            _onApply = onApply;
        }

        public void Tick(float deltaTime)
        {
            try
            {
                if (_config == null || !_config.Enabled)
                {
                    ResetState();
                    return;
                }

                _pollTimer += deltaTime;
                if (_pollTimer < 0.5f) return;

                float step = _pollTimer;
                _pollTimer = 0f;

                if (_cachedWorld == null)
                    _cachedWorld = UnityEngine.Object.FindObjectOfType<GameWorld>();
                else if (_cachedWorld != null && _cachedWorld.MainPlayer == null)
                    _cachedWorld = UnityEngine.Object.FindObjectOfType<GameWorld>() ?? _cachedWorld;

                GameWorld world = _cachedWorld;
                Player localPlayer = (world != null) ? world.MainPlayer : null;

                if (localPlayer == null || !localPlayer.IsYourPlayer)
                {
                    if (_lastPlayer != null)
                        Plugin.LogInfo("离开战局或本地玩家已销毁，重置本局状态。");
                    ResetState();
                    return;
                }

                // 同一玩家实例在一局内保持不变；引用变了说明是新战局的新实例
                if (!ReferenceEquals(_lastPlayer, localPlayer))
                {
                    _lastPlayer = localPlayer;
                    CurrentPlayer = localPlayer;
                    _appliedThisRaid = false;
                    _elapsedSinceDetected = 0f;
                    Plugin.LogInfo("检测到本地玩家进入战局，将在 " + _config.ApplyDelaySeconds.ToString("0.0") + " 秒后施加 Buff。");
                    return;
                }

                if (!_appliedThisRaid)
                {
                    _elapsedSinceDetected += step;
                    if (_elapsedSinceDetected >= _config.ApplyDelaySeconds)
                    {
                        _appliedThisRaid = true;
                        _onApply?.Invoke(localPlayer);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.LogError("RaidWatcher.Tick 异常: " + ex);
            }
        }

        public void ForceRefreshCurrentRaid()
        {
            // 配置运行中开启 Enable 且本局还没应用时，重置延迟计时以尽快生效
            if (_config != null && _config.Enabled && !_appliedThisRaid)
                _elapsedSinceDetected = _config.ApplyDelaySeconds;
        }

        private void ResetState()
        {
            _lastPlayer = null;
            CurrentPlayer = null;
            _appliedThisRaid = false;
            _elapsedSinceDetected = 0f;
            _cachedWorld = null;
        }
    }
}
