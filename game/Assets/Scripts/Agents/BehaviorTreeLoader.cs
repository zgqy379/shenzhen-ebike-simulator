using System;
using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.Agents
{
    /// <summary>
    /// 把 AI 配置里的行为树 JSON（<c>courier.bt.json</c> 等的 <c>root</c> 节点）装成可执行树。
    ///
    /// 节点类型（与配置 nodeTypes 一致）：
    ///   Sequence / Selector / Parallel / Inverter / Repeat / Cooldown / Condition / Action / Wait。
    /// 解析失败不抛异常，逐条进 errors；坏节点整枝跳过，不让一棵坏树把整批 Agent 拖死。
    /// </summary>
    public static class BehaviorTreeLoader
    {
        public static BehaviorTree Load(string name, JsonValue rootJson, IAgentActions actions, out List<string> errors)
        {
            errors = new List<string>();
            BehaviorTree tree = new BehaviorTree();
            tree.Name = name;
            if (rootJson == null || rootJson.Kind != JsonKind.Object)
            {
                errors.Add(name + "：行为树缺 root 或 root 不是对象");
                return tree;
            }
            tree.Root = BuildNode(rootJson, actions, errors, name);
            tree.Errors = errors;
            return tree;
        }

        private static BehaviorNode BuildNode(JsonValue node, IAgentActions actions, List<string> errors, string path)
        {
            string type = node.StringOr("type", null);
            if (string.IsNullOrEmpty(type))
            {
                errors.Add(path + "：节点缺 type");
                return null;
            }

            switch (type)
            {
                case "Sequence":
                {
                    SequenceNode seq = new SequenceNode(path + "/Sequence");
                    AppendChildren(c => seq.Add(c), node, actions, errors, path);
                    return seq;
                }
                case "Selector":
                {
                    SelectorNode sel = new SelectorNode(path + "/Selector");
                    AppendChildren(c => sel.Add(c), node, actions, errors, path);
                    return sel;
                }
                case "Parallel":
                {
                    ParallelNode par = new ParallelNode(path + "/Parallel");
                    AppendChildren(c => par.Add(c), node, actions, errors, path);
                    return par;
                }
                case "Inverter":
                {
                    InverterNode inv = new InverterNode(path + "/Inverter");
                    inv.Child = FirstChild(node, actions, errors, path);
                    return inv;
                }
                case "Repeat":
                {
                    int count = (int)node.NumberOr("count", -1);
                    RepeatNode rep = new RepeatNode(path + "/Repeat", count);
                    rep.Child = FirstChild(node, actions, errors, path);
                    return rep;
                }
                case "Cooldown":
                {
                    double seconds = node.NumberOr("seconds", 0);
                    CooldownNode cd = new CooldownNode(path + "/Cooldown", seconds);
                    cd.Child = FirstChild(node, actions, errors, path);
                    return cd;
                }
                case "Condition":
                {
                    ConditionNode cond = new ConditionNode(path + "/Condition");
                    cond.Key = node.StringOr("key", null);
                    cond.Op = node.StringOr("op", "==");
                    cond.Value = BbValue.FromJson(node["value"]);
                    if (string.IsNullOrEmpty(cond.Key)) errors.Add(path + "：Condition 缺 key");
                    return cond;
                }
                case "Action":
                {
                    ActionNode act = new ActionNode(path + "/Action");
                    act.Key = node.StringOr("key", null);
                    act.Actions = actions;
                    if (string.IsNullOrEmpty(act.Key))
                    {
                        errors.Add(path + "：Action 缺 key");
                        return null;
                    }
                    return act;
                }
                case "Wait":
                {
                    return new WaitNode(path + "/Wait", node.NumberOr("seconds", 0));
                }
            }

            errors.Add(path + "：不认识的节点类型 " + type);
            return null;
        }

        private static void AppendChildren(Action<BehaviorNode> add, JsonValue node,
            IAgentActions actions, List<string> errors, string path)
        {
            JsonValue children = node["children"];
            if (children == null || children.Kind != JsonKind.Array)
            {
                errors.Add(path + "：" + node.StringOr("type", "?") + " 缺 children");
                return;
            }
            for (int i = 0; i < children.Count; i++)
            {
                BehaviorNode child = BuildNode(children[i], actions, errors, path + "[" + i + "]");
                if (child != null) add(child);
            }
        }

        private static BehaviorNode FirstChild(JsonValue node, IAgentActions actions, List<string> errors, string path)
        {
            JsonValue children = node["children"];
            if (children == null || children.Kind != JsonKind.Array || children.Count == 0) return null;
            return BuildNode(children[0], actions, errors, path + "[0]");
        }
    }
}