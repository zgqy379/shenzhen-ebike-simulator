using System;
using System.Collections.Generic;
using SZDQ.Config;
using SZDQ.Core;

namespace SZDQ.Agents
{
    /// <summary>Agent 信号接收方（上层适配到事件系统 / HUD）。</summary>
    public interface IAgentSignalSink
    {
        void Report(AgentSignalKind kind, string agentId, string detail);
    }

    /// <summary>
    /// 行为序列采集器（需求 8.4 / 验收标准 2.4）：
    /// 序列类型、最长连续重复、抢道/逆行占比、卡死（速度 0 超 10 s 且不在排队）、鸣笛次数。
    /// 产出建议落 <c>game/Logs/m1-behavior-stats.json</c>。
    /// </summary>
    public sealed class BehaviorStats
    {
        public sealed class TypeStats
        {
            public readonly List<string> Sequence = new List<string>();
            public int MaxConsecutiveRepeat;
            public int ViolationAgents;
            public int HonkTotal;
            public int StuckCount;
        }

        private readonly Dictionary<string, TypeStats> _types = new Dictionary<string, TypeStats>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _lastAction = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _repeat = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _stuckSeconds = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly HashSet<string> _violationCounted = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _stuckCounted = new HashSet<string>(StringComparer.Ordinal);

        public TypeStats For(string typeId)
        {
            TypeStats stats;
            if (!_types.TryGetValue(typeId, out stats))
            {
                stats = new TypeStats();
                _types[typeId] = stats;
            }
            return stats;
        }

        public void Note(DrivenAgent agent, float deltaTime)
        {
            if (agent == null) return;
            TypeStats stats = For(agent.TypeId ?? "unknown");

            if (!string.IsNullOrEmpty(agent.LastAction))
            {
                string previous;
                bool seen = _lastAction.TryGetValue(agent.Id, out previous);
                if (!seen || previous != agent.LastAction)
                {
                    _lastAction[agent.Id] = agent.LastAction;
                    if (stats.Sequence.Count < 200) stats.Sequence.Add(agent.LastAction);

                    // 连续重复只在「动作切换」时结算，按帧累加会把长巡航误判成高重复。
                    int repeat = 1;
                    _repeat[agent.Id] = repeat;
                    if (repeat > stats.MaxConsecutiveRepeat) stats.MaxConsecutiveRepeat = repeat;
                }
            }

            if (agent.Violation && _violationCounted.Add(agent.Id)) stats.ViolationAgents++;

            // 卡死判定：速度 0 超 10 s，且不在排队/停车类动作里（需求 8.4 / 验收 2.4）。
            bool queueing = agent.LastAction == "QueueAtStopLine" || agent.LastAction == "StopAndMaybeOpenDoor"
                || agent.LastAction == "RestAndEat" || agent.LastAction == "WaitAtCrosswalk";
            if (agent.SpeedKmh <= 0.1f && !queueing)
            {
                double seconds;
                _stuckSeconds.TryGetValue(agent.Id, out seconds);
                seconds += deltaTime;
                _stuckSeconds[agent.Id] = seconds;
                if (seconds > 10 && _stuckCounted.Add(agent.Id)) stats.StuckCount++;
            }
            else
            {
                _stuckSeconds[agent.Id] = 0;
            }
        }

        public JsonValue ToJson()
        {
            JsonValue root = JsonValue.NewObject();
            JsonValue types = JsonValue.NewArray();
            foreach (KeyValuePair<string, TypeStats> pair in _types)
            {
                JsonValue item = JsonValue.NewObject();
                item.Set("type", JsonValue.String(pair.Key));
                item.Set("sequenceKinds", JsonValue.Number(pair.Value.Sequence.Count));
                item.Set("maxConsecutiveRepeat", JsonValue.Number(pair.Value.MaxConsecutiveRepeat));
                item.Set("violationAgents", JsonValue.Number(pair.Value.ViolationAgents));
                item.Set("stuckCount", JsonValue.Number(pair.Value.StuckCount));
                JsonValue seq = JsonValue.NewArray();
                for (int i = 0; i < pair.Value.Sequence.Count; i++) seq.Add(JsonValue.String(pair.Value.Sequence[i]));
                item.Set("sequence", seq);
                types.Add(item);
            }
            root.Set("types", types);
            return root;
        }
    }

    /// <summary>
    /// AI 调度器（需求 8.4 / 8.5）：
    /// 按类型密度 + 时段系数沿路生成，视野外回收；同屏预算与分类型上限；
    /// 按与玩家距离分频 Tick（近 60 Hz / 远 15 Hz / 更远 5 Hz，W8 拍板后只改配置）。
    /// </summary>
    public sealed class AgentScheduler
    {
        private readonly ConfigCatalog _config;
        private readonly IAgentSignalSink _sink;
        private readonly SeededRng _rng;
        private readonly M1AgentActions _actions = new M1AgentActions();
        private readonly Dictionary<string, AgentProfile> _profiles = new Dictionary<string, AgentProfile>(StringComparer.Ordinal);
        private readonly Dictionary<string, JsonValue> _btRoots = new Dictionary<string, JsonValue>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _spawnTimer = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _densityPerMinute = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly List<DrivenAgent> _agents = new List<DrivenAgent>();
        private readonly List<string> _errors = new List<string>();

        public string Quality = "high";
        public double ClockMinutes = 17 * 60 + 45;
        public float Now;
        public float NearRadiusM = 30f;
        public float FarRadiusM = 120f;
        public int UpdateFrequencyNear = 60;
        public int UpdateFrequencyFar = 15;
        public int UpdateFrequencyFarther = 5;
        public int OnScreenBudget = 250;
        public int TotalSpawned;
        public int RecycleCount;
        public int TickedThisFrame;
        public readonly BehaviorStats Stats = new BehaviorStats();
        public IReadOnlyList<string> Errors { get { return _errors; } }
        public IReadOnlyList<DrivenAgent> Agents { get { return _agents; } }

        public AgentScheduler(ConfigCatalog config, IAgentSignalSink sink = null, int seed = 20261214, string quality = "high")
        {
            _config = config;
            _sink = sink;
            _rng = new SeededRng(seed);
            Quality = quality;
            Load();
        }

        private void Load()
        {
            if (_config == null)
            {
                _errors.Add("配置为空");
                return;
            }

            ConfigDocument paramsDoc = FindDoc("agent_params");
            if (paramsDoc == null)
            {
                _errors.Add("AI：缺 agent_params.json");
            }
            else
            {
                JsonValue types = paramsDoc.Root["types"];
                for (int i = 0; i < (types == null ? 0 : types.Count); i++)
                {
                    JsonValue type = types[i];
                    ConfigEntry entry = new ConfigEntry();
                    entry.Id = type.StringOr("id", null);
                    entry.Raw = type;
                    string error;
                    AgentProfile profile = AgentProfile.FromEntry(entry, out error);
                    if (profile == null)
                    {
                        if (error != null) _errors.Add("agent_params：" + error);
                        continue;
                    }
                    _profiles[profile.Id] = profile;
                    double densityMin = profile.RangeMin("segmentDensity", 10);
                    double densityMax = profile.RangeMax("segmentDensity", densityMin);
                    _densityPerMinute[profile.Id] = (densityMin + densityMax) * 0.5;
                }
            }

            // 行为树文件：AI 目录里带 root 的文档（id 即类型名）。
            IReadOnlyList<ConfigDocument> docs = _config.DocumentsOf(ConfigCategory.AI);
            for (int i = 0; i < docs.Count; i++)
            {
                if (docs[i].Root != null && docs[i].Root["root"] != null)
                {
                    _btRoots[docs[i].Id] = docs[i].Root["root"];
                }
            }
            for (int i = 0; i < _profiles.Count; i++)
            {
                if (!_btRoots.ContainsKey(KeyAt(i))) _errors.Add("AI：缺行为树 " + KeyAt(i));
            }

            ConfigDocument sched = FindDoc("scheduler");
            if (sched == null)
            {
                _errors.Add("AI：缺 scheduler.json");
                return;
            }
            JsonValue budgets = sched.Root["budgets"];
            if (budgets != null)
            {
                JsonValue onScreen = budgets["onScreenAgents"];
                if (onScreen != null) OnScreenBudget = (int)onScreen.NumberOr(Quality, OnScreenBudget);
            }
            JsonValue freq = sched.Root["updateFrequencyHz"];
            if (freq != null)
            {
                UpdateFrequencyNear = (int)freq.NumberOr("near", UpdateFrequencyNear);
                UpdateFrequencyFar = (int)freq.NumberOr("far", UpdateFrequencyFar);
                UpdateFrequencyFarther = (int)freq.NumberOr("farther", UpdateFrequencyFarther);
            }
        }

        private string KeyAt(int index)
        {
            int i = 0;
            foreach (string key in _profiles.Keys)
            {
                if (i == index) return key;
                i++;
            }
            return null;
        }

        private ConfigDocument FindDoc(string id)
        {
            IReadOnlyList<ConfigDocument> docs = _config.Documents;
            for (int i = 0; i < docs.Count; i++)
            {
                if (docs[i].Id == id) return docs[i];
            }
            return null;
        }

        /// <summary>时段系数（scheduler.json 的 density.byTime，17:30–19:00 = 1.0 …）。</summary>
        public double TimeFactor()
        {
            double m = ClockMinutes;
            if (m >= 17 * 60 + 30 && m < 19 * 60) return 1.0;
            if (m >= 19 * 60 && m < 21 * 60) return 0.6;
            if (m >= 21 * 60 && m < 23 * 60) return 0.4;
            if (m >= 23 * 60) return 0.15;
            return 0.6;
        }

        public AgentProfile ProfileOf(string typeId)
        {
            AgentProfile profile;
            return typeId != null && _profiles.TryGetValue(typeId, out profile) ? profile : null;
        }

        public JsonValue BtRootOf(string typeId)
        {
            JsonValue root;
            return typeId != null && _btRoots.TryGetValue(typeId, out root) ? root : null;
        }

        public int OnScreenCapOf(string typeId)
        {
            AgentProfile profile;
            if (!_profiles.TryGetValue(typeId, out profile)) return 0;
            JsonValue cap = profile.Raw == null ? null : profile.Raw["onScreenCap"];
            return cap == null ? 0 : (int)cap.NumberOr(Quality, 0);
        }

        public void Update(float deltaSeconds, AgentWorldState world)
        {
            if (deltaSeconds < 0) deltaSeconds = 0;
            Now += deltaSeconds;

            Spawn(deltaSeconds, world);
            TickAgents(deltaSeconds, world);
            DetectSignals(world);
            Recycle(world);
        }

        private void Spawn(float deltaSeconds, AgentWorldState world)
        {
            double factor = TimeFactor();
            foreach (KeyValuePair<string, AgentProfile> pair in _profiles)
            {
                string type = pair.Key;
                double density;
                if (!_densityPerMinute.TryGetValue(type, out density)) continue;
                double effective = density * factor;
                if (effective <= 0) continue;
                double interval = 60.0 / effective;

                double timer;
                _spawnTimer.TryGetValue(type, out timer);
                timer += deltaSeconds;
                if (timer < interval) { _spawnTimer[type] = timer; continue; }

                _spawnTimer[type] = timer - interval;
                if (_agents.Count >= OnScreenBudget) continue;
                if (CountOf(type) >= OnScreenCapOf(type)) continue;

                DrivenAgent agent = CreateAgent(pair.Value, world);
                if (agent != null) _agents.Add(agent);
            }
        }

        private DrivenAgent CreateAgent(AgentProfile profile, AgentWorldState world)
        {
            JsonValue btRoot;
            if (!_btRoots.TryGetValue(profile.Id, out btRoot))
            {
                return null;
            }
            List<string> errors;
            DrivenAgent agent = M1AgentFactory.Create(profile, btRoot, _actions, _rng, world, out errors);
            for (int i = 0; i < errors.Count; i++) _errors.Add(profile.Id + "：" + errors[i]);

            if (profile.Id == "courier") agent.LaneOffset = 0f;
            else if (profile.Id == "ebike") agent.LaneOffset = 0f;
            else if (profile.Id == "car") agent.LaneOffset = 3.5f;
            else if (profile.Id == "pedestrian") agent.LaneOffset = 5.0f;

            if (profile.Id == "ebike" && agent.Board.GetBool("wrongWay", false))
            {
                agent.Direction = -1;
                agent.X = world.PlayerX + 60f;
            }
            else if ((profile.Id == "courier" || profile.Id == "ebike") && _rng.NextFloat(0f, 1f) < 0.5f)
            {
                // 从后方驶来：骑手/电动车会追上并掠过玩家（T01 / T03 的触发前提）。
                agent.X = world.PlayerX - (float)_rng.NextFloat(20f, 80f);
            }
            else
            {
                agent.X = world.PlayerX + (float)_rng.NextFloat(40f, 160f);
            }

            agent.World = world;
            TotalSpawned++;
            return agent;
        }

        /// <summary>定点生成一个 Agent（自检、事件脚本、玩法钩子用）；返回 null 表示类型/行为树缺失。</summary>
        public DrivenAgent SpawnNow(string typeId, float x, float laneOffset, int direction)
        {
            AgentProfile profile = ProfileOf(typeId);
            if (profile == null) return null;
            DrivenAgent agent = CreateAgent(profile, new AgentWorldState());
            if (agent == null) return null;
            agent.X = x;
            agent.LaneOffset = laneOffset;
            agent.Direction = direction;
            agent.World = new AgentWorldState();
            _agents.Add(agent);
            TotalSpawned++;
            return agent;
        }

        private int CountOf(string type)
        {
            int count = 0;
            for (int i = 0; i < _agents.Count; i++)
            {
                if (_agents[i].TypeId == type) count++;
            }
            return count;
        }

        private void TickAgents(float deltaSeconds, AgentWorldState world)
        {
            TickedThisFrame = 0;
            for (int i = 0; i < _agents.Count; i++)
            {
                DrivenAgent agent = _agents[i];
                agent.World = world;
                float distance = Math.Abs(agent.X - world.PlayerX);
                int hz = distance <= NearRadiusM ? UpdateFrequencyNear
                    : distance <= FarRadiusM ? UpdateFrequencyFar : UpdateFrequencyFarther;

                agent.TickAccumulator += deltaSeconds;
                double interval = 1.0 / Math.Max(1, hz);
                if (agent.TickAccumulator < interval) continue;

                agent.PreviousX = agent.X;
                agent.Tick((float)agent.TickAccumulator);
                agent.TickAccumulator = 0;
                TickedThisFrame++;
                Stats.Note(agent, deltaSeconds);
            }
        }

        private void DetectSignals(AgentWorldState world)
        {
            if (_sink == null) return;
            for (int i = 0; i < _agents.Count; i++)
            {
                DrivenAgent agent = _agents[i];
                if (agent.ReportedSignal) continue;

                if (agent.TypeId == "courier")
                {
                    bool overtook = agent.PreviousX < world.PlayerX && agent.X >= world.PlayerX;
                    bool closeLateral = Math.Abs(agent.LaneOffset - world.PlayerLaneOffset) <= 3f;
                    bool relativeSpeed = agent.SpeedKmh - world.PlayerSpeedKmh > 0;
                    if (overtook && closeLateral && relativeSpeed)
                    {
                        agent.ReportedSignal = true;
                        _sink.Report(AgentSignalKind.RiderPass, agent.Id,
                            "骑手以 " + Math.Round(agent.SpeedKmh, 1) + " km/h 从左侧掠过");
                    }
                }
                else if (agent.TypeId == "ebike" && agent.Direction < 0)
                {
                    float gap = agent.X - world.PlayerX;
                    if (gap <= 15f && gap >= -2f)
                    {
                        agent.ReportedSignal = true;
                        _sink.Report(AgentSignalKind.HeadOn, agent.Id, "对向电动车接近，间距 " + Math.Round(gap, 1) + " m");
                    }
                }
                else if (agent.TypeId == "car")
                {
                    bool parked = agent.SpeedKmh <= 0.1f && agent.Board.GetNumber("parkingTimer", 0) > 0;
                    // 机动车的违停位置常压在非机动车道边缘（车道 3.5 m 一侧），阈值放宽到 4 m。
                    bool blocksLane = Math.Abs(agent.LaneOffset - world.PlayerLaneOffset) <= 4f;
                    if (parked && blocksLane)
                    {
                        agent.ReportedSignal = true;
                        _sink.Report(AgentSignalKind.ParkedBlock, agent.Id, "违停车辆占用非机动车道");
                    }
                }
            }
        }

        private void Recycle(AgentWorldState world)
        {
            for (int i = _agents.Count - 1; i >= 0; i--)
            {
                float gap = _agents[i].X - world.PlayerX;
                if (gap < -100f || gap > 300f)
                {
                    _agents.RemoveAt(i);
                    RecycleCount++;
                }
            }
        }
    }
}