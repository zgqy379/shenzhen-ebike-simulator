using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Agents
{
    /// <summary>行为树动作的执行入口（动作 key → 具体实现）。</summary>
    public interface IAgentActions
    {
        NodeStatus Execute(string key, Agent agent, float deltaTime);
    }

    /// <summary>能提供黑board 的 Agent（行为树条件节点用）。</summary>
    public interface IBtAgent
    {
        Blackboard Board { get; }
    }

    /// <summary>选择节点：从左到右找第一个不失败的子节点；全部失败才失败。</summary>
    public sealed class SelectorNode : BehaviorNode
    {
        private readonly List<BehaviorNode> _children = new List<BehaviorNode>();

        public SelectorNode(string name) : base(name)
        {
        }

        public IReadOnlyList<BehaviorNode> Children { get { return _children; } }

        public SelectorNode Add(BehaviorNode child)
        {
            if (child != null) _children.Add(child);
            return this;
        }

        public override NodeStatus Tick(Agent agent, float deltaTime)
        {
            for (int i = 0; i < _children.Count; i++)
            {
                NodeStatus status = _children[i].Tick(agent, deltaTime);
                if (status != NodeStatus.Failure) return status;
            }
            return NodeStatus.Failure;
        }

        public override void Reset()
        {
            for (int i = 0; i < _children.Count; i++) _children[i].Reset();
        }
    }

    /// <summary>并行节点：任一失败即失败；有 Running 则 Running；全部成功才成功。</summary>
    public sealed class ParallelNode : BehaviorNode
    {
        private readonly List<BehaviorNode> _children = new List<BehaviorNode>();

        public ParallelNode(string name) : base(name)
        {
        }

        public ParallelNode Add(BehaviorNode child)
        {
            if (child != null) _children.Add(child);
            return this;
        }

        public override NodeStatus Tick(Agent agent, float deltaTime)
        {
            bool running = false;
            for (int i = 0; i < _children.Count; i++)
            {
                NodeStatus status = _children[i].Tick(agent, deltaTime);
                if (status == NodeStatus.Failure) return NodeStatus.Failure;
                if (status == NodeStatus.Running) running = true;
            }
            return running ? NodeStatus.Running : NodeStatus.Success;
        }

        public override void Reset()
        {
            for (int i = 0; i < _children.Count; i++) _children[i].Reset();
        }
    }

    /// <summary>反转节点：Success ↔ Failure，Running 透传。</summary>
    public sealed class InverterNode : BehaviorNode
    {
        public BehaviorNode Child;

        public InverterNode(string name) : base(name)
        {
        }

        public override NodeStatus Tick(Agent agent, float deltaTime)
        {
            if (Child == null) return NodeStatus.Failure;
            NodeStatus status = Child.Tick(agent, deltaTime);
            if (status == NodeStatus.Success) return NodeStatus.Failure;
            if (status == NodeStatus.Failure) return NodeStatus.Success;
            return status;
        }

        public override void Reset()
        {
            if (Child != null) Child.Reset();
        }
    }

    /// <summary>重复节点：子节点成功 count 次后成功；count ≤ 0 表示一直重复。</summary>
    public sealed class RepeatNode : BehaviorNode
    {
        public BehaviorNode Child;
        public int Count;
        private int _completed;

        public RepeatNode(string name, int count) : base(name)
        {
            Count = count;
        }

        public override NodeStatus Tick(Agent agent, float deltaTime)
        {
            if (Child == null) return NodeStatus.Failure;
            NodeStatus status = Child.Tick(agent, deltaTime);
            if (status != NodeStatus.Success) return status;
            _completed++;
            Child.Reset();
            if (Count > 0 && _completed >= Count) return NodeStatus.Success;
            return NodeStatus.Running;
        }

        public override void Reset()
        {
            _completed = 0;
            if (Child != null) Child.Reset();
        }
    }

    /// <summary>冷却节点：每隔 seconds 秒才允许子节点跑一次；不在冷却窗口内返回 Failure。</summary>
    public sealed class CooldownNode : BehaviorNode
    {
        public BehaviorNode Child;
        public double Seconds;
        private double _elapsed;

        public CooldownNode(string name, double seconds) : base(name)
        {
            Seconds = seconds;
            _elapsed = seconds;
        }

        public override NodeStatus Tick(Agent agent, float deltaTime)
        {
            _elapsed += deltaTime;
            if (_elapsed < Seconds) return NodeStatus.Failure;
            if (Child == null) return NodeStatus.Failure;
            NodeStatus status = Child.Tick(agent, deltaTime);
            if (status == NodeStatus.Success) _elapsed = 0;
            return status;
        }

        public override void Reset()
        {
            _elapsed = Seconds;
            if (Child != null) Child.Reset();
        }
    }

    /// <summary>条件节点：黑board key 按 op 与配置值比较。</summary>
    public sealed class ConditionNode : BehaviorNode
    {
        public string Key;
        public string Op;
        public BbValue Value;

        public ConditionNode(string name) : base(name)
        {
        }

        public override NodeStatus Tick(Agent agent, float deltaTime)
        {
            IBtAgent bt = agent as IBtAgent;
            if (bt == null || bt.Board == null) return NodeStatus.Failure;
            return bt.Board.Compare(Key, Op, Value) ? NodeStatus.Success : NodeStatus.Failure;
        }
    }

    /// <summary>动作节点：把 key 交给 <see cref="IAgentActions"/>。</summary>
    public sealed class ActionNode : BehaviorNode
    {
        public string Key;
        public IAgentActions Actions;

        public ActionNode(string name) : base(name)
        {
        }

        public override NodeStatus Tick(Agent agent, float deltaTime)
        {
            if (Actions == null || string.IsNullOrEmpty(Key)) return NodeStatus.Failure;
            return Actions.Execute(Key, agent, deltaTime);
        }
    }

    /// <summary>等待节点：seconds 秒内 Running，到点 Success。</summary>
    public sealed class WaitNode : BehaviorNode
    {
        public double Seconds;
        private double _elapsed;

        public WaitNode(string name, double seconds) : base(name)
        {
            Seconds = seconds;
        }

        public override NodeStatus Tick(Agent agent, float deltaTime)
        {
            _elapsed += deltaTime;
            if (_elapsed < Seconds) return NodeStatus.Running;
            return NodeStatus.Success;
        }

        public override void Reset()
        {
            _elapsed = 0;
        }
    }

    /// <summary>一棵行为树：持有根节点，按 Agent 驱动。</summary>
    public sealed class BehaviorTree
    {
        public string Name;
        public BehaviorNode Root;
        public List<string> Errors = new List<string>();

        public NodeStatus Tick(Agent agent, float deltaTime)
        {
            if (Root == null) return NodeStatus.Failure;
            return Root.Tick(agent, deltaTime);
        }

        public void Reset()
        {
            if (Root != null) Root.Reset();
        }
    }
}