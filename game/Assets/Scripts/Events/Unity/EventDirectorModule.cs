using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SZDQ.Config;
using SZDQ.Game;
using UnityEngine;

namespace SZDQ.Events
{
    /// <summary>
    /// 事件模块（M1 Phase 6）：把 <see cref="EventDirectorCore"/> 接进六模块启动流程。
    ///
    /// 装配方式：场景胶水组件 new 一个本模块并 <c>GameBootstrap.AddModule</c>；
    /// 玩法层每帧 <see cref="SetRideState"/> 填快照，发生交互时 <see cref="PushSignal"/>；
    /// HUD / 音频订阅 <see cref="Director"/> 的 Presented / Resolved 回调。
    ///
    /// 证据：结算与触发全量写进 <c>game/Logs/m1-events.json</c>（不入库）。
    /// </summary>
    public sealed class EventDirectorModule : IGameModule
    {
        private GameContext _context;
        private EventCatalog _catalog;
        private EventDirectorCore _director;
        private RideState _state;
        private string _logPath;

        public string ModuleName { get { return "Events"; } }
        public EventDirectorCore Director { get { return _director; } }
        public EventCatalog Catalog { get { return _catalog; } }

        /// <summary>
        /// 可选事件白名单（M0 五分钟闭环切片用）：非空时只启用列出的 event id，
        /// 其余事件（随机暴雨/时间窗/其它信号事件）不进入本模块的目录，避免抢占事件槽与冷却。
        /// 默认 null → 完整 12 事件（M1 行为不变）。
        /// </summary>
        public string[] EventIdFilter;

        public bool Initialize(GameContext context)
        {
            _context = context;
            _catalog = EventCatalog.Build(context == null ? null : context.Config);
            if (EventIdFilter != null && EventIdFilter.Length > 0)
            {
                _catalog = _catalog.Subset(EventIdFilter);
            }

            for (int i = 0; i < _catalog.Errors.Count; i++)
            {
                if (_context != null) _context.Report(ModuleName, _catalog.Errors[i]);
            }

            if (_catalog.All.Count == 0)
            {
                if (_context != null) _context.Report(ModuleName, "没有可用的 M1 事件配置；事件系统不启用");
                return false;
            }

            _director = new EventDirectorCore(_catalog);
            _director.Presented += OnPresented;
            _director.Resolved += OnResolved;

            _logPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "m1-events.json"));
            Debug.Log("[Events] 事件系统就绪：" + _catalog.All.Count + " 个事件，配置错误 "
                + _catalog.Errors.Count + " 条");
            return true;
        }

        public void Tick(float deltaTime)
        {
            if (_director != null) _director.Update(deltaTime, _state);
        }

        public void Shutdown()
        {
            WriteEvidence();
        }

        /// <summary>玩法层每帧填骑行快照。</summary>
        public void SetRideState(RideState state)
        {
            _state = state;
        }

        /// <summary>玩法层上报交互信号（骑手掠过、红灯转绿、被拦停…）。</summary>
        public void PushSignal(EventSignalKind kind)
        {
            if (_director != null) _director.PushSignal(kind);
        }

        /// <summary>HUD 调用：玩家点了选择按钮。</summary>
        public bool OfferChoice(string choiceId)
        {
            return _director != null && _director.OfferChoice(choiceId);
        }

        /// <summary>HUD 调用：玩家做了微应对按钮。</summary>
        public bool OfferMicro(string microId)
        {
            return _director != null && _director.OfferMicro(microId);
        }

        private void OnPresented(EventDefinition def)
        {
            // 事件层音频（需求 10.1）：事件层高优先级、可打断。接线由 Audio 模块按 audioId 播。
            Debug.Log("[Events] 呈现 " + def.Id + " " + def.Name + "（音频 " + def.AudioId + "）");
        }

        private void OnResolved(EventOutcome outcome)
        {
            Debug.Log("[Events] 结算 " + outcome.EventId + " 分支 " + outcome.BranchId
                + "，钱包 " + outcome.WalletDeltaYuan + "，状态 " + outcome.StatusDelta
                + (string.IsNullOrEmpty(outcome.ChronicleUnlock) ? string.Empty : "，解锁见闻录 " + outcome.ChronicleUnlock));
        }

        private void WriteEvidence()
        {
            if (_director == null || string.IsNullOrEmpty(_logPath)) return;
            try
            {
                string dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                JsonValue root = JsonValue.NewObject();
                root.Set("schemaVersion", JsonValue.Number(1));
                root.Set("generatedBy", JsonValue.String("M1 Phase 6 事件框架 · 运行时日志（EventDirectorModule）"));
                root.Set("seed", JsonValue.Number(_director.Seed));

                JsonValue events = JsonValue.NewArray();
                IReadOnlyList<EventLogRecord> log = _director.Log;
                for (int i = 0; i < log.Count; i++) events.Add(log[i].ToJson());
                root.Set("entries", events);

                JsonValue unlocked = JsonValue.NewArray();
                foreach (string name in _director.UnlockedChronicle) unlocked.Add(JsonValue.String(name));
                root.Set("unlockedChronicle", unlocked);

                JsonValue totals = JsonValue.NewObject();
                totals.Set("walletDeltaYuan", JsonValue.Number(_director.TotalWalletDeltaYuan));
                totals.Set("statusDelta", JsonValue.Number(_director.TotalStatusDelta));
                totals.Set("eventCount", JsonValue.Number(_director.Log.Count));
                root.Set("totals", totals);

                File.WriteAllText(_logPath, root.ToJson(), new UTF8Encoding(false));
                Debug.Log("[Events] 证据写入 " + _logPath);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Events] 写证据失败（不影响结算）：" + e.Message);
            }
        }
    }
}