using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// AI 电动车对象池（M0 要求"重复物体用对象池"，技术架构设计也把对象池列为必备手段）。
///
/// M0 的规模很小：活跃 10 个、备用若干。池的价值不在省这点实例化开销，
/// 而在于先把"回收 → 重生"这条链路跑通，M1 加密度与远处车流时不用改 AI 脚本。
///
/// 池只负责"谁在场、谁回收、下一个放哪"，具体行为在 AICruiser 里，避免池越长越像上帝类。
/// </summary>
public class M0TrafficPool : MonoBehaviour
{
    [Header("池规模")]
    [Tooltip("场上保持的活跃 AI 数量。M0 需求是 10。")]
    public int targetActive = 10;

    [Header("重生")]
    [Tooltip("重生的 Z 位置。主角起点在 z=4，负值即主角身后；放在身后是为了不在玩家眼前凭空出现。")]
    public float spawnZ = -10f;

    [Tooltip("可复现的随机种子。改它能换一批车流节奏。")]
    public int randomSeed = 20261213;

    [Tooltip("重生时的巡航速度范围，km/h。")]
    public Vector2 spawnSpeedRangeKmh = new Vector2(12f, 22f);

    [Header("车道")]
    [Tooltip("可用的车道中心 X 坐标：非机动车道 4.4；机动车道双向各一条。")]
    public float[] laneCenterX = new float[] { 4.4f, 1.75f, -1.75f };

    private readonly List<AICruiser> _all = new List<AICruiser>();
    private readonly List<AICruiser> _idle = new List<AICruiser>();
    private System.Random _rng;

    private struct InitialPose
    {
        public AICruiser Cruiser;
        public Vector3 Pos;
        public float LaneX;
        public bool WasActive;
    }
    private readonly List<InitialPose> _initialPoses = new List<InitialPose>();
    private bool _posesCaptured;

    /// <summary>池里注册的全部 AI（含未激活的）。</summary>
    public IReadOnlyList<AICruiser> All
    {
        get { return _all; }
    }

    /// <summary>当前活跃数量。</summary>
    public int ActiveCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _all.Count; i++)
            {
                AICruiser c = _all[i];
                if (c != null && c.gameObject.activeSelf) n++;
            }
            return n;
        }
    }

    /// <summary>池容量。</summary>
    public int Capacity
    {
        get { return _all.Count; }
    }

    private void Awake()
    {
        if (_rng == null) _rng = new System.Random(randomSeed);
        RebuildFromScene();
        CaptureInitialPoses();
    }

    /// <summary>
    /// 运行时从场景重建登记表。_all / _idle 是私有只读列表，Unity 不序列化；
    /// 编辑器生成器 Register 过的登记信息保存不进场景，运行时池会是空的
    /// （HUD 显示「AI 0 / 池 0」，回收也不补车）。这里在 Awake 时把场景里已有的
    /// AICruiser 全部补登记（含未激活的备用车），不依赖场景序列化。
    /// </summary>
    private void RebuildFromScene()
    {
        AICruiser[] existing = FindObjectsOfType<AICruiser>(true);
        for (int i = 0; i < existing.Length; i++)
        {
            AICruiser cruiser = existing[i];
            if (cruiser == null || _all.Contains(cruiser)) continue;
            Register(cruiser, cruiser.gameObject.activeSelf);
        }
    }

    /// <summary>
    /// 把一个 AI 实例登记进池。active 为 false 的实例会作为备用，等回收时再生。
    /// </summary>
    public void Register(AICruiser cruiser, bool active)
    {
        if (cruiser == null) return;
        if (_rng == null) _rng = new System.Random(randomSeed);

        cruiser.pool = this;
        _all.Add(cruiser);

        if (active)
        {
            cruiser.gameObject.SetActive(true);
            cruiser.enabled = true;
        }
        else
        {
            cruiser.gameObject.SetActive(false);
            cruiser.enabled = false;
            _idle.Add(cruiser);
        }
    }

    /// <summary>
    /// 回收：从场上摘下来，立刻尝试补一个同规格的车回场上，保证活跃数不掉。
    /// 回收不是销毁，实例留在池里复用。
    /// </summary>
    public void Recycle(AICruiser cruiser)
    {
        if (cruiser == null) return;
        if (!_idle.Contains(cruiser))
        {
            cruiser.gameObject.SetActive(false);
            cruiser.enabled = false;
            _idle.Add(cruiser);
        }
        TryFill();
    }

    /// <summary>把活跃数补到 targetActive，池里没有空闲实例时宁可不补，也不运行时 Instantiate。</summary>
    public void TryFill()
    {
        while (ActiveCount < targetActive && _idle.Count > 0)
        {
            if (!SpawnOne()) break;
        }
    }

    private void CaptureInitialPoses()
    {
        _initialPoses.Clear();
        for (int i = 0; i < _all.Count; i++)
        {
            AICruiser c = _all[i];
            if (c == null) continue;
            InitialPose ip;
            ip.Cruiser = c;
            ip.Pos = c.transform.position;
            ip.LaneX = c.laneCenterX;
            ip.WasActive = c.gameObject.activeSelf;
            _initialPoses.Add(ip);
        }
        _posesCaptured = true;
    }

    /// <summary>
    /// r9：「再来一次」把 AI 车流恢复到本局开局的初始快照。
    /// 原实现只复位骑手不整理 AI，前几轮在 S4 慢速推行段尾随的 AI 会越积越多并堵死在终点线前（z=173~194），
    /// 第 3/7 轮后整排车把车道封死。恢复初始分布后每轮路况与首轮一致，同时保留对象池复用（不 Instantiate/Destroy）。
    /// </summary>
    public void ResetToInitial()
    {
        if (_rng == null) _rng = new System.Random(randomSeed);
        if (!_posesCaptured) CaptureInitialPoses();

        for (int i = 0; i < _all.Count; i++)
        {
            AICruiser c = _all[i];
            if (c == null) continue;
            if (c.gameObject.activeSelf) c.gameObject.SetActive(false);
            c.enabled = false;
            if (!_idle.Contains(c)) _idle.Add(c);
        }

        int restored = 0;
        for (int i = 0; i < _initialPoses.Count; i++)
        {
            InitialPose ip = _initialPoses[i];
            if (ip.Cruiser == null || !ip.WasActive) continue;
            AICruiser c = ip.Cruiser;
            _idle.Remove(c);
            c.gameObject.SetActive(true);
            c.enabled = true;
            c.ResetForSpawn(ip.LaneX, ip.Pos.z, c.cruiseSpeedKmh, randomSeed + i * 977 + restored);
            c.transform.position = ip.Pos;
            restored++;
        }
        TryFill();
        Debug.Log("[M0TrafficPool] 再来一次已复位初始车流：恢复初始活跃=" + restored + "，当前场上活跃=" + ActiveCount);
    }

    private bool SpawnOne()
    {
        if (_idle.Count == 0) return false;
        int idx = _idle.Count - 1;
        AICruiser cruiser = _idle[idx];
        _idle.RemoveAt(idx);
        if (cruiser == null) return true;

        float laneX = laneCenterX != null && laneCenterX.Length > 0
            ? laneCenterX[_rng.Next(laneCenterX.Length)]
            : 4.4f;
        float speed = Mathf.Lerp(spawnSpeedRangeKmh.x, spawnSpeedRangeKmh.y, (float)_rng.NextDouble());

        cruiser.gameObject.SetActive(true);
        cruiser.enabled = true;
        cruiser.ResetForSpawn(laneX, spawnZ - (float)_rng.NextDouble() * 5f, speed, _rng.Next());
        return true;
    }
}
