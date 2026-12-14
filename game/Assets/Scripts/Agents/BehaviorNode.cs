using System;
using System.Collections.Generic;

namespace SZDQ.Agents
{
    /// <summary>行为树节点的执行结果。</summary>
    public enum NodeStatus
    {
        /// <summary>成功。</summary>
        Success,
        /// <summary>失败。</summary>
        Failure,
        /// <summary>还在跑（下帧继续）。</summary>
        Running
    }

    /// <summary>
    /// 行为树节点基类。
    ///
    /// 本轮只立**结构与注册入口**：节点类型由 <see cref="BehaviorNodeRegistry"/> 按名字注册，
    /// 将来配置 JSON 里写 <c>"node": "Wait"</c> 就能装配出对应节点；
    /// 具体节点（等待、转向、跟车…）等行为配置到位后再补。
    /// </summary>
    public abstract class BehaviorNode
    {
        /// <summary>节点名（调试用）。</summary>
        public string Name { get; set; }

        protected BehaviorNode(string name)
        {
            Name = name ?? GetType().Name;
        }

        /// <summary>执行一次；返回 Running 表示下帧继续。</summary>
        public abstract NodeStatus Tick(Agent agent, float deltaTime);

        /// <summary>复位（回到初始状态）。</summary>
        public virtual void Reset()
        {
        }
    }

    /// <summary>
    /// 顺序节点：依次执行子节点，任一失败即失败；全部成功才成功。
    /// 属于结构件（不是占位空壳），行为树配置到位后可直接被 JSON 装配。
    /// </summary>
    public sealed class SequenceNode : BehaviorNode
    {
        private readonly List<BehaviorNode> _children = new List<BehaviorNode>();

        public SequenceNode(string name) : base(name)
        {
        }

        /// <summary>子节点（只读）。</summary>
        public IReadOnlyList<BehaviorNode> Children
        {
            get { return _children; }
        }

        /// <summary>追加一个子节点。</summary>
        public SequenceNode Add(BehaviorNode child)
        {
            if (child != null) _children.Add(child);
            return this;
        }

        public override NodeStatus Tick(Agent agent, float deltaTime)
        {
            for (int i = 0; i < _children.Count; i++)
            {
                NodeStatus status = _children[i].Tick(agent, deltaTime);
                if (status != NodeStatus.Success) return status;
            }
            return NodeStatus.Success;
        }

        public override void Reset()
        {
            for (int i = 0; i < _children.Count; i++) _children[i].Reset();
        }
    }

    /// <summary>
    /// 行为树节点注册入口：按名字登记节点工厂，供配置 JSON 按名装配。
    ///
    /// 为什么用「名字 + 工厂」而不是反射：反射在 IL2CPP 下要额外保留类型，
    /// 而且拼错名字要到运行时才炸；用注册表可以在装配时立刻报「未注册的类型」。
    /// </summary>
    public sealed class BehaviorNodeRegistry
    {
        private readonly Dictionary<string, Func<BehaviorNode>> _factories =
            new Dictionary<string, Func<BehaviorNode>>(StringComparer.Ordinal);

        /// <summary>已注册的类型名（只读）。</summary>
        public IReadOnlyCollection<string> RegisteredTypes
        {
            get { return _factories.Keys; }
        }

        /// <summary>注册一个节点工厂（同名覆盖前者并返回 false）。</summary>
        public bool Register(string typeName, Func<BehaviorNode> factory)
        {
            if (string.IsNullOrEmpty(typeName) || factory == null) return false;
            if (_factories.ContainsKey(typeName)) return false;
            _factories[typeName] = factory;
            return true;
        }

        /// <summary>按名字造一个节点；没注册返回 false。</summary>
        public bool TryCreate(string typeName, out BehaviorNode node)
        {
            node = null;
            Func<BehaviorNode> factory;
            if (string.IsNullOrEmpty(typeName) || !_factories.TryGetValue(typeName, out factory)) return false;
            node = factory();
            return node != null;
        }
    }
}
