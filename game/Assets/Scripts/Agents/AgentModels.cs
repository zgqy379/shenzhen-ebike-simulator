using System;
using System.Collections.Generic;
using SZDQ.Config;
using SZDQ.Core;

namespace SZDQ.Agents
{
    /// <summary>Agent → 玩法事件的信号（不直接依赖 SZDQ.Events，边界由上层适配）。</summary>
    public enum AgentSignalKind
    {
        RiderPass = 0,
        HeadOn = 1,
        ParkedBlock = 2
    }

    /// <summary>一个 Agent 能看到的玩法世界（玩家位置、信号灯、天气相关状态）。</summary>
    public struct AgentWorldState
    {
        public float PlayerX;
        public float PlayerSpeedKmh;
        public float PlayerLaneOffset;
        public string SignalState;
        public bool PlayerViolating;
        public bool ObstacleAhead;
        public bool Rain;
    }

    /// <summary>AI 配置里 <c>types[]</c> 的一项（含 onScreenCap / segmentDensity / cruiseSpeed / 待实测参数）。</summary>
    public sealed class AgentProfile
    {
        public string Id;
        public string Label;
        public double SpeedMin;
        public double SpeedMax;
        public bool IsPedestrian;
        public JsonValue Raw;

        public static AgentProfile FromEntry(ConfigEntry entry, out string error)
        {
            error = null;
            if (entry == null || entry.Raw == null)
            {
                error = "AI types 条目为空";
                return null;
            }
            JsonValue raw = entry.Raw;
            AgentProfile profile = new AgentProfile();
            profile.Id = entry.Id;
            profile.Label = raw.StringOr("label", entry.Label);
            profile.Raw = raw;

            JsonValue speed = raw["cruiseSpeedKmh"] ?? raw["cruiseSpeedMps"];
            if (speed == null)
            {
                error = profile.Id + "：缺 cruiseSpeedKmh / cruiseSpeedMps";
                return null;
            }
            profile.SpeedMin = speed.NumberOr("min", 0);
            profile.SpeedMax = speed.NumberOr("max", profile.SpeedMin);
            profile.IsPedestrian = raw["cruiseSpeedMps"] != null;
            if (profile.IsPedestrian)
            {
                // m/s → km/h，运行时统一用 km/h
                profile.SpeedMin *= 3.6;
                profile.SpeedMax *= 3.6;
            }
            return profile;
        }

        public double Param(string key, double fallback)
        {
            JsonValue node = Raw == null ? null : Raw[key];
            if (node == null) return fallback;
            if (node.Kind == JsonKind.Number) return node.NumberValue;
            return node.NumberOr("value", fallback);
        }

        public double RangeMin(string key, double fallback)
        {
            JsonValue node = Raw == null ? null : Raw[key];
            return node == null ? fallback : node.NumberOr("min", fallback);
        }

        public double RangeMax(string key, double fallback)
        {
            JsonValue node = Raw == null ? null : Raw[key];
            return node == null ? fallback : node.NumberOr("max", fallback);
        }
    }

    /// <summary>
    /// 数据驱动的 Agent：黑board + 行为树 + 动作集，沿路线一维推进（X 为里程）。
    /// 位置/朝向的引擎映射留给 Unity 适配层；这一层可离线跑。
    /// </summary>
    public sealed class DrivenAgent : Agent, IBtAgent
    {
        public string TypeId;
        public string Label;
        public Blackboard Board = new Blackboard();
        public BehaviorTree Tree;
        public IAgentActions Actions;

        public float LaneOffset;
        public int Direction = 1;
        public float DesiredSpeedKmh;
        public double CruiseMinKmh;
        public double CruiseMaxKmh;
        // IBtAgent 要求属性；字段保持 public 便于行为动作直接改。
        Blackboard IBtAgent.Board { get { return Board; } }

        public string LastAction;
        public int ActionCount;
        public int HonkCount;
        public bool Violation;
        public bool ReportedSignal;
        public bool DoorOpen;
        /// <summary>分频 Tick 的累计时间（调度器按距离分频后使用）。</summary>
        public double TickAccumulator;
        /// <summary>上一次 Tick 前的里程（信号检测判断「是否越过玩家」）。</summary>
        public float PreviousX;
        public AgentWorldState World;

        /// <summary>Agent 与玩家的纵向距离（米）：正数表示在玩家前方。</summary>
        public float ForwardDistanceM
        {
            get { return X - World.PlayerX; }
        }

        public DrivenAgent(string id, ConfigEntry typeConfig) : base(id, typeConfig)
        {
        }

        public override void Tick(float deltaTime)
        {
            Board.SetNumber("deltaTime", deltaTime);
            Board.SetNumber("playerX", World.PlayerX);
            Board.SetNumber("playerLateralDistance", Math.Abs(LaneOffset - World.PlayerLaneOffset));
            Board.SetText("signalState", World.SignalState ?? "green");
            Board.SetBool("playerViolating", World.PlayerViolating);
            Board.SetNumber("obstacleAhead", World.ObstacleAhead ? 1 : 0);

            if (Tree != null) Tree.Tick(this, deltaTime);

            // 底层移动：动作只改速度与车道偏移，位移在这里统一积分。
            X += Direction * (float)(SpeedKmh / 3.6) * deltaTime;
        }

        public override void Reset()
        {
            base.Reset();
            SpeedKmh = 0;
            LastAction = null;
            ReportedSignal = false;
            if (Tree != null) Tree.Reset();
        }
    }

    /// <summary>
    /// M1 动作集：配置 JSON 里的 Action key → 具体行为。
    /// 数值全部取自 AI 配置 / 需求锚点，代码不另造常量（除明确的简化系数）。
    /// </summary>
    public sealed class M1AgentActions : IAgentActions
    {
        public NodeStatus Execute(string key, Agent agent, float deltaTime)
        {
            DrivenAgent a = agent as DrivenAgent;
            if (a == null) return NodeStatus.Failure;

            a.LastAction = key;
            a.ActionCount++;

            switch (key)
            {
                case "CruiseAlongSpline":
                case "WalkOnSidewalk":
                    a.SpeedKmh = a.DesiredSpeedKmh;
                    break;

                case "CutQueue":
                    a.SpeedKmh = (float)Math.Min(a.CruiseMaxKmh * 1.15, 50);
                    a.LaneOffset -= 1.2f;
                    a.Violation = true;
                    break;

                case "QueueAtStopLine":
                case "WaitAtCrosswalk":
                    a.SpeedKmh = 0;
                    break;

                case "SprintStart":
                    a.SpeedKmh = (float)a.CruiseMaxKmh;
                    break;

                case "FollowWithSafeDistance":
                    a.SpeedKmh = Math.Max(0, a.SpeedKmh * 0.6f);
                    break;

                case "HonkAndEducate":
                    a.HonkCount++;
                    a.SpeedKmh = Math.Max(0, a.SpeedKmh * 0.8f);
                    break;

                case "RestAndEat":
                    a.SpeedKmh = 0;
                    a.Board.SetNumber("restTimer", 5);
                    a.Board.SetBool("hasFood", true);
                    break;

                case "PullIntoBusStop":
                    a.SpeedKmh = Math.Max(0, a.SpeedKmh * 0.3f);
                    a.LaneOffset = 4.0f;
                    break;

                case "StopAndMaybeOpenDoor":
                    a.SpeedKmh = 0;
                    if (a.Board.GetBool("doorOpenChance", false)) a.DoorOpen = true;
                    break;

                case "MaybeOpenDoor":
                    if (a.Board.GetNumber("playerLateralDistance", 99) < 1.5) a.DoorOpen = true;
                    break;

                case "OvertakeWithLateralOffset":
                    a.SpeedKmh = (float)a.CruiseMaxKmh;
                    a.LaneOffset -= 1.0f;
                    break;

                case "WalkWithUmbrella":
                case "CrossStreet":
                case "PeekFromBetweenCars":
                    a.SpeedKmh = a.DesiredSpeedKmh;
                    break;

                default:
                    // 配置里出现未实现的动作：不静默吞掉，记在接受度日志里。
                    a.Board.SetText("unknownAction", key);
                    a.SpeedKmh = a.DesiredSpeedKmh;
                    break;
            }
            return NodeStatus.Success;
        }
    }

    /// <summary>按 AI 配置造 Agent：参数入口 → 黑board 初值，行为树按配置装载。</summary>
    public static class M1AgentFactory
    {
        public static DrivenAgent Create(AgentProfile profile, JsonValue btRoot, IAgentActions actions,
            SeededRng rng, AgentWorldState world, out List<string> errors)
        {
            errors = new List<string>();
            DrivenAgent agent = new DrivenAgent(profile.Id + "-" + Math.Abs(rng.NextUInt()).ToString("x"), null);
            agent.TypeId = profile.Id;
            agent.Label = profile.Label;
            agent.CruiseMinKmh = profile.SpeedMin;
            agent.CruiseMaxKmh = profile.SpeedMax;
            agent.DesiredSpeedKmh = (float)rng.NextFloat((float)profile.SpeedMin, (float)profile.SpeedMax);
            agent.World = world;
            agent.Board.SetNumber("desiredSpeed", agent.DesiredSpeedKmh);
            agent.Board.SetNumber("startOffsetSeconds", rng.NextFloat(0.3f, 0.8f));
            agent.Board.SetText("signalState", world.SignalState ?? "green");
            agent.Board.SetNumber("obstacleAhead", 0);
            agent.Board.SetBool("playerViolating", world.PlayerViolating);

            switch (profile.Id)
            {
                case "courier":
                    agent.Board.SetNumber("orderCountdown",
                        rng.NextFloat(0, (float)profile.Param("orderCountdownTimeoutSeconds", 300)));
                    agent.Board.SetBool("hasFood", rng.NextFloat(0f, 1f) > 0.2f);
                    agent.Board.SetNumber("riskPreference", profile.Param("riskPreference", 0.85));
                    agent.Board.SetNumber("laneOffset", 0);
                    agent.Board.SetNumber("restTimer", 0);
                    break;

                case "ebike":
                    agent.Board.SetBool("wrongWay", rng.NextFloat(0f, 1f) < profile.Param("wrongWayProbability", 0.1));
                    agent.Board.SetNumber("overtakeSpace", 10);
                    agent.Board.SetNumber("laneOffset", 0);
                    break;

                case "car":
                    agent.Board.SetBool("isBus", rng.NextFloat(0f, 1f) < 0.15f);
                    agent.Board.SetBool("busStopAhead", rng.NextFloat(0f, 1f) < 0.3f);
                    agent.Board.SetNumber("parkingTimer",
                        rng.NextFloat(0f, 1f) < profile.Param("illegalParkingChance", 0.2) ? 20 : 0);
                    agent.Board.SetBool("doorOpenChance", rng.NextFloat(0f, 1f) < 0.5f);
                    agent.Board.SetNumber("laneIndex", 1);
                    break;

                case "pedestrian":
                    agent.Board.SetBool("umbrella", world.Rain);
                    agent.Board.SetNumber("crossChance", profile.Param("crossChance", 0.2));
                    agent.Board.SetBool("ghostWarning", false);
                    agent.Board.SetBool("onSidewalk", true);
                    agent.Board.SetBool("hasFood", true);
                    break;
            }

            agent.Tree = BehaviorTreeLoader.Load(profile.Id, btRoot, actions, out errors);
            agent.Actions = actions;
            return agent;
        }
    }
}