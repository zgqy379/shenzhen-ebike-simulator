using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Agents
{
    /// <summary>
    /// Agent 基类：所有有行为的主体（AI 车流、主角、行人）的共同底座。
    ///
    /// 这一层**只立结构，不定行为**：行为参数（数量、速度区间、车道等）由
    /// AI 配置的 <c>types[]</c> 条目给出（<see cref="ConfigEntry"/>，原始 JSON 在
    /// <see cref="ConfigEntry.Raw"/>），行为细节等行为树配置 JSON 到位后再填。
    ///
    /// 为什么不做成 MonoBehaviour：
    ///   Agent 要能脱离引擎单测（离线自检里就能跑），
    ///   位置与朝向用抽象的数值表达，由具体实现（未来的 AICruiser 适配器）负责映射。
    /// </summary>
    public abstract class Agent
    {
        /// <summary>标识（调试与日志用）。</summary>
        public string Id { get; set; }

        /// <summary>是否参与 Tick。</summary>
        public bool Enabled { get; set; }

        /// <summary>当前位置（米，引擎坐标系）。</summary>
        public float X { get; set; }

        /// <summary>当前朝向（度，绕 Y 轴）。</summary>
        public float HeadingDeg { get; set; }

        /// <summary>当前速度（km/h）。</summary>
        public float SpeedKmh { get; set; }

        /// <summary>
        /// 这个 Agent 用的 AI 配置条目（AI 类别 <c>types[]</c> 里的一项，
        /// 条目 id 是 Agent 类型名如 <c>courier</c> / <c>ebike</c>）。
        /// 由上层在构造时注入——Agent 自己不去读全局配置。
        /// </summary>
        public ConfigEntry TypeConfig { get; private set; }

        protected Agent(string id, ConfigEntry typeConfig)
        {
            Id = id ?? string.Empty;
            Enabled = true;
            TypeConfig = typeConfig;
        }

        /// <summary>每帧推进。</summary>
        public abstract void Tick(float deltaTime);

        /// <summary>复位（对象池重用时调用）。</summary>
        public virtual void Reset()
        {
        }
    }

    /// <summary>
    /// Agent 登记表：统一注册、批量 Tick 与回收。
    ///
    /// 引擎侧的对象池（<c>M0TrafficPool</c>）目前仍由 M0 自己管；
    /// 这里立的是接口层，等行为树配置到位后再决定由谁持有真正的池。
    /// </summary>
    public sealed class AgentRegistry
    {
        private readonly List<Agent> _agents = new List<Agent>();

        /// <summary>已登记的 Agent（只读）。</summary>
        public IReadOnlyList<Agent> Agents
        {
            get { return _agents; }
        }

        /// <summary>登记一个 Agent（重复登记同一个实例会被忽略）。</summary>
        public bool Register(Agent agent)
        {
            if (agent == null) return false;
            if (_agents.Contains(agent)) return false;
            _agents.Add(agent);
            return true;
        }

        /// <summary>注销一个 Agent。</summary>
        public bool Unregister(Agent agent)
        {
            return agent != null && _agents.Remove(agent);
        }

        /// <summary>批量 Tick（被禁用的跳过）。</summary>
        public void Tick(float deltaTime)
        {
            for (int i = 0; i < _agents.Count; i++)
            {
                Agent agent = _agents[i];
                if (!agent.Enabled) continue;
                agent.Tick(deltaTime);
            }
        }

        /// <summary>全部复位。</summary>
        public void ResetAll()
        {
            for (int i = 0; i < _agents.Count; i++) _agents[i].Reset();
        }

        /// <summary>清空登记表。</summary>
        public void Clear()
        {
            _agents.Clear();
        }
    }
}
