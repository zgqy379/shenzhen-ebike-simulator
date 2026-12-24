using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

/// <summary>
/// M0 五分钟闭环切片的自动化跑测驱动（仅命令行显式传 -m0-event-autodrive 时启用）。
/// 用途：不抢桌面焦点、不依赖键鼠注入，走 RiderController.SetAutoDrive 与 M0EventRideBridge 公共入口，
/// 自动跑完「起步 → R01 呈现 → 自动选第一分支 → 结算 → 再来一次」，并用 ScreenCapture 落盘游戏内截图。
/// 可选参数：-m0-event-autorestart（结算后自动点再来一次）、-m0-event-autorestart-loop（每次结算后循环再来一次，供 10 min soak 持续负载）、-m0-event-autoquit（跑完退出并写完成标记）。
/// P2 起：接管到 SectionDirector 的切段，每进一段补一张带 HUD 的截图 m0-auto-sec-&lt;段id&gt;.png（S4 推行等 1.9 s 待车速落到 6 km/h）。
/// 默认不启用，对正常玩法与构建零影响。
/// </summary>
public sealed class M0LoopAutoDriver : MonoBehaviour
{
    public const string DriveFlag = "-m0-event-autodrive";
    public const string RestartFlag = "-m0-event-autorestart";
    public const string LoopRestartFlag = "-m0-event-autorestart-loop";
    public const string QuitFlag = "-m0-event-autoquit";

    private M0EventRideBridge _bridge;
    private RiderController _rider;
    private string _logsDir;
    private float _startAt;
    private bool _driving;
    private bool _wasChoice;
    private bool _wasSummary;
    private bool _restarted;
    private int _autoRestarts;
    private float _resolvedAt = -1f;
    private float _summaryAt = -1f;
    private float _lastDiagAt = -1f;
    private string _lastSectionId = string.Empty;
    private Vector3 _lastStallPos;
    private float _stallSecs;
    private float _lastStallLogAt = -10f;
    private float _refZ = float.NaN;
    private float _noProgressSecs;
    private float _bypassUntil = -1f;
    private float _bypassTargetX = 4.4f;
    private float _bypassStartX = 4.4f;
    private float _bypassSide = 1f;
    private float _restartGraceUntil = -1f;

    /// <summary>被卡住时打印骑手周围车流的实时状态（位置/状态/车速/目标车速），仅 -m0-event-autodrive 下生效。</summary>
    private void DumpStall(Vector3 rp)
    {
        Debug.Log(string.Format(CultureInfo.InvariantCulture,
            "[M0LoopAutoStall] rider z={0:F2} x={1:F2} secs={2:F0}", rp.z, rp.x, _stallSecs));
        AICruiser[] all = FindObjectsOfType<AICruiser>(true);
        System.Array.Sort(all, (a, b) => a.transform.position.z.CompareTo(b.transform.position.z));
        for (int i = 0; i < all.Length; i++)
        {
            AICruiser c = all[i];
            if (c == null) continue;
            Vector3 p = c.transform.position;
            if (p.z < rp.z - 4f || p.z > rp.z + 14f) continue;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[M0LoopAutoStall] ai={0} active={1} en={2} z={3:F2} x={4:F2} lane={5:F2} state={6} kmh={7:F1} target={8:F1}",
                c.name, c.gameObject.activeInHierarchy, c.enabled, p.z, p.x, c.laneCenterX, c.State, c.SpeedKmh, c.TargetSpeedKmh));
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (!HasFlag(DriveFlag)) return;
        if (FindObjectOfType<M0LoopAutoDriver>() != null) return;
        if (FindObjectOfType<RiderController>() == null) return;
        GameObject go = new GameObject("[M0LoopAutoDriver]");
        DontDestroyOnLoad(go);
        go.AddComponent<M0LoopAutoDriver>();
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        _rider = FindObjectOfType<RiderController>();
        _bridge = FindObjectOfType<M0EventRideBridge>();
        _logsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
        Directory.CreateDirectory(_logsDir);
        _startAt = Time.unscaledTime;
        Debug.Log("[M0LoopAuto] 自动跑测就绪：1 秒后起步，日志目录 " + _logsDir);

        yield return new WaitForSecondsRealtime(0.6f);
        Shot("m0-auto-01-idle");
        yield return new WaitForSecondsRealtime(0.5f);
        _restartGraceUntil = Time.unscaledTime + 2.5f;
        _driving = true;
    }

    private void Update()
    {
        if (_rider == null) _rider = FindObjectOfType<RiderController>();
        if (_rider != null && _driving) DriveStep(_rider);

        // P2：切段取证——每进一段补一张带 HUD 的截图（S4 推行等车速落到 6 km/h 再拍）。
        SectionDirector sections = SectionDirector.Instance;
        if (sections != null && sections.Active && _driving)
        {
            string sid = sections.CurrentId;
            if (!string.IsNullOrEmpty(sid) && sid != _lastSectionId)
            {
                _lastSectionId = sid;
                float delay = sections.Pushing ? 1.9f : 0.7f;
                StartCoroutine(DelayedShot("m0-auto-sec-" + sid, delay));
                Debug.Log("[M0LoopAuto] 进入路段 " + sid + " " + sections.Current.Name
                    + "，限速 " + sections.LimitKmh.ToString("0") + (sections.Pushing ? "（推行）" : "")
                    + "，计划截图 m0-auto-sec-" + sid);
            }
        }

        // P2 取证：每秒一行遥测（位置 / 内部车速 / 真实里程），用来核对「里程≈真实位移」并诊断被 AI 车流顶住等卡点。
        if (_driving && _rider != null && Time.unscaledTime - _lastDiagAt >= 1f)
        {
            _lastDiagAt = Time.unscaledTime;
            SectionDirector sd = SectionDirector.Instance;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[M0LoopAutoDiag] t={0:F1} z={1:F2} x={2:F2} kmh={3:F1} odo={4:F1} sec={5}",
                Time.unscaledTime - _startAt, _rider.transform.position.z, _rider.transform.position.x,
                _rider.SpeedKmh, _rider.DistanceMeters, sd != null && sd.Active ? sd.CurrentId : "-"));
            // 2026-12-21 P7.2 soak 诊断：仪表车速 >1 km/h 但位移几乎为 0 视为被卡住，累计到 2 s / 每 5 s 打一条车流快照。
            Vector3 rp = _rider.transform.position;
            if (_rider.SpeedKmh > 1f && (rp - _lastStallPos).sqrMagnitude < 0.05f * 0.05f) _stallSecs += 1f;
            else { _stallSecs = 0f; _lastStallLogAt = -10f; }
            _lastStallPos = rp;
            if (_stallSecs >= 2f && _stallSecs - _lastStallLogAt >= 5f)
            {
                _lastStallLogAt = _stallSecs;
                DumpStall(rp);
            }
        }

        if (_bridge == null)
        {
            _bridge = FindObjectOfType<M0EventRideBridge>();
            return;
        }

        bool choice = _bridge.ChoiceActive;
        if (choice && !_wasChoice)
        {
            StartCoroutine(DelayedShot("m0-auto-02-event", 0.35f));
        }
        else if (!choice && _wasChoice)
        {
            _resolvedAt = Time.unscaledTime;
        }
        _wasChoice = choice;

        if (_resolvedAt > 0f && Time.unscaledTime - _resolvedAt > 0.35f)
        {
            _resolvedAt = -1f;
            StartCoroutine(DelayedShot("m0-auto-03-consequence", 0.25f));
        }

        bool summary = _bridge.SummaryVisible;
        if (summary && !_wasSummary)
        {
            _summaryAt = Time.unscaledTime;
            StartCoroutine(DelayedShot("m0-auto-04-summary", 0.5f));
        }
        _wasSummary = summary;

        bool loopRestart = HasFlag(LoopRestartFlag);
        if ((loopRestart || HasFlag(RestartFlag)) && summary && (loopRestart || !_restarted)
            && _summaryAt > 0f && Time.unscaledTime - _summaryAt > 2.4f)
        {
            if (!loopRestart) _restarted = true;
            _autoRestarts++;
            _bridge.RestartRun();
            // 重开会把骑手传送回起点，必须同步复位循迹参考里程与受阻绕行计时，
            // 否则上一轮终点 _refZ≈195m 会让新一轮 z≈0 在 2.2s 后被误判为「无进展受阻」而斜向绕行。
            _refZ = float.NaN;
            _noProgressSecs = 0f;
            _bypassUntil = -1f;
            _bypassTargetX = 4.4f;
            _bypassStartX = 4.4f;
            _restartGraceUntil = Time.unscaledTime + 2.5f;
            _stallSecs = 0f;
            _lastStallLogAt = -10f;
            if (_rider != null) { _rider.SetAutoDrive(true, 1f, 0f, 0f); _rider.SetAutoReverse(0f); }
            Debug.Log("[M0LoopAuto] 已自动触发再来一次，等待第 " + (_autoRestarts + 1) + " 轮"
                + (loopRestart ? "（soak 循环）" : string.Empty));
            if (!loopRestart) StartCoroutine(AfterRestart());
        }
    }

    /// <summary>
    /// 自动跑测循迹驾驶（仅 -m0-event-autodrive 开启且 _driving=true 时调用；全程走 SetAutoDrive 公共输入接口，
    /// 不关碰撞、不瞬移、不改限速与 S4 推行规则）：
    /// 1) 瞄准非机动车道中心前方 8m 引导点算航向误差给转向（与 CityModeDirector autopilot 同公式），撞偏后自行回正；
    /// 2) 正前方 10m 内探测到同车道 AI 慢车时提前收油/轻刹保持安全车距，避免满油盲目追尾；
    /// 3) 纵向位置长时间不前进（前车临停/横挡/卡在障碍角）时，交替选左右横向绕行目标绕开，脱困后回到车道中心。
    /// </summary>
    /// <summary>
    /// 沿碰撞体或 AI 车行进方向的净空距离探测（米）：仅作自动领航辅助判断，不改物理碰撞与车速上限。
    /// </summary>
    private static float ProbeClearance(Vector3 origin, Vector3 dir, float maxDist, Transform self)
    {
        Vector3 d = new Vector3(dir.x, 0f, dir.z);
        if (d.sqrMagnitude < 1e-4f) d = Vector3.forward;
        d.Normalize();
        RaycastHit[] hits = Physics.RaycastAll(origin + Vector3.up * 0.55f, d, maxDist, ~0, QueryTriggerInteraction.Ignore);
        float best = maxDist;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || c.transform.IsChildOf(self)) continue;
            // 忽略触发器外其它非地面、非低矮标线的实体碰撞面（y 高度过滤已在 origin+0.55m 水平射线上保证）
            if (hits[i].distance < best) best = hits[i].distance;
        }
        return best;
    }

    private void DriveStep(RiderController rider)
    {
        if (rider == null) return;
        float dt = Mathf.Max(0.001f, Time.unscaledDeltaTime);
        Vector3 rp = rider.transform.position;
        float speedMs = rider.SpeedKmh / 3.6f;
        float now = Time.unscaledTime;

        const float laneCenterX = 4.4f; // M0Demo 非机动车道中心（sections.json worlds.m0demo.bikeLaneCenterX）
        float safeMinX = Mathf.Max(2.0f, rider.lateralClampEnabled ? rider.lateralMinX + 0.35f : 2.0f);
        float safeMaxX = Mathf.Min(6.3f, rider.lateralClampEnabled ? rider.lateralMaxX - 0.35f : 6.3f);
        if (safeMaxX < safeMinX) safeMaxX = safeMinX;

        // r8e 修复（针对 r8d 起点振荡根因）：
        // 1) 正常循迹以「累计净前进 ≥0.45m 刷新基准 _refZ」统计停滞；全程前进绕行不倒车，避免倒车后退吃掉窗口导致永不刷新。
        // 2) 起步/重开后 2.5s 宽限期不触发脱困，给车正常加速时间。
        // 3) 触发阈值 4.5s（远小于官方 maxStallSec 20s 红线），脱困时先探测左右两侧净空选更空的一侧，
        //    脱困未脱离原车道中心 0.9m 前不被跟车刹停拽回零速（保持可转向的最小车速），绕出后再恢复正常安全车距。
        if (float.IsNaN(_refZ))
        {
            _refZ = rp.z;
            _noProgressSecs = 0f;
        }
        float dz = rp.z - _refZ;
        if (dz >= 0.45f)
        {
            _refZ = rp.z;
            _noProgressSecs = 0f;
        }
        else
        {
            _noProgressSecs += dt;
        }

        bool bypassing = now < _bypassUntil;
        if (!bypassing && now >= _restartGraceUntil && _noProgressSecs >= 4.5f)
        {
            float leftX = Mathf.Clamp(laneCenterX - 1.85f, safeMinX, safeMaxX);
            float rightX = Mathf.Clamp(laneCenterX + 1.85f, safeMinX, safeMaxX);
            Vector3 dirL = new Vector3(leftX - rp.x, 0f, 7.0f).normalized;
            Vector3 dirR = new Vector3(rightX - rp.x, 0f, 7.0f).normalized;
            float clrL = ProbeClearance(rp, dirL, 14f, rider.transform);
            float clrR = ProbeClearance(rp, dirR, 14f, rider.transform);

            float chosenX;
            // 两侧净空差距明显时直接选更空侧；接近时换另一侧避免反复挤同一侧
            if (clrR > clrL + 1.5f) chosenX = rightX;
            else if (clrL > clrR + 1.5f) chosenX = leftX;
            else
            {
                _bypassSide = -_bypassSide;
                chosenX = _bypassSide > 0f ? rightX : leftX;
            }

            _bypassTargetX = chosenX;
            _bypassStartX = rp.x;
            _bypassUntil = now + 5.5f;
            _noProgressSecs = 0f;
            _refZ = rp.z;
            bypassing = true;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[M0LoopAuto] 纵向受阻超过 4.5s（z={0:F2} x={1:F2}），斜向脱困绕行至 x={2:F2}（左净空 {3:F1}m / 右净空 {4:F1}m）",
                rp.z, rp.x, _bypassTargetX, clrL, clrR));
        }
        else if (bypassing && now >= _bypassUntil)
        {
            bypassing = false;
            _refZ = rp.z;
            _noProgressSecs = -1.5f; // 回正与加速缓冲 1.5s
        }

        float targetX = bypassing ? _bypassTargetX : laneCenterX;
        Vector2 here = new Vector2(rp.x, rp.z);
        Vector2 aim = new Vector2(targetX, rp.z + (bypassing ? 5.5f : 8f));
        Vector2 delta = aim - here;
        float desiredYaw = Mathf.Atan2(delta.x, delta.y) * Mathf.Rad2Deg;
        float err = Mathf.DeltaAngle(rider.transform.eulerAngles.y, desiredYaw);
        float steer = bypassing ? Mathf.Clamp(err / 8f, -0.85f, 0.85f) : Mathf.Clamp(err / 12f, -0.75f, 0.75f);

        float throttle = bypassing ? 0.9f : 1f;
        float brake = 0f;

        // 前向交通感知：正常行驶时保持 ≥2.0m 净车距平滑跟车，但最低目标车速不低于 1.2m/s（避免 1km/h 龟速丧失转向能力）；
        // 仅在贴脸 <1.45m 急刹停车时允许刹停，随后由 4.5s 脱困逻辑横向绕行，不让跟车与脱困互相抵消。
        Vector3 fwd = rider.transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
        fwd.Normalize();
        RaycastHit[] hits = Physics.RaycastAll(rp + Vector3.up * 0.6f, fwd, 10f, ~0, QueryTriggerInteraction.Ignore);
        float nearestGap = float.MaxValue;
        float nearestAiMs = 0f;
        Vector3 lateralDir = Vector3.Cross(Vector3.up, fwd);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || c.transform.IsChildOf(rider.transform)) continue;
            AICruiser ai = c.GetComponentInParent<AICruiser>();
            if (ai == null) continue;
            Vector3 toAi = ai.transform.position - rp;
            float lateralOff = Mathf.Abs(Vector3.Dot(toAi, lateralDir));
            if (lateralOff > 1.05f) continue;
            if (hits[i].distance < nearestGap)
            {
                nearestGap = hits[i].distance;
                nearestAiMs = ai.SpeedKmh / 3.6f;
            }
        }

        bool stillInsideOriginLane = Mathf.Abs(rp.x - _bypassStartX) < 0.9f;
        if (bypassing && stillInsideOriginLane)
        {
            // 脱困变道初期：不被原车道正前方慢车刹停；若正前方贴脸有障碍，收油保持低速可转向（不低于 2.2m/s 目标）
            float frontClear = ProbeClearance(rp, fwd, 5f, rider.transform);
            if (frontClear < 1.3f)
            {
                throttle = 0.45f; // 轻给油维持转向能力并配合侧向 steer 尽快偏出
                brake = speedMs > 1.4f ? Mathf.Clamp01((speedMs - 1.4f) * 0.8f) : 0f;
            }
            else
            {
                throttle = 0.92f;
                brake = 0f;
            }
        }
        else if (nearestGap < float.MaxValue)
        {
            float keepGap = 2.0f;
            float vWant = Mathf.Min(nearestAiMs + 0.5f, Mathf.Max(1.2f, (nearestGap - keepGap) * 1.2f));
            if (nearestGap < 1.45f) vWant = 0f;
            if (speedMs > vWant + 0.12f)
            {
                throttle = 0f;
                brake = Mathf.Clamp01((speedMs - vWant) * 0.55f);
            }
            else if (speedMs > vWant)
            {
                throttle = Mathf.Min(throttle, 0.2f);
            }
        }

        if (!bypassing && Mathf.Abs(err) > 25f) throttle = Mathf.Min(throttle, 0.35f);
        rider.SetAutoDrive(true, throttle, brake, steer);
        // 统一显式清零倒车量：本版全程前进绕行不倒车，杜绝倒车后退污染 _refZ 与反相转向甩头
        rider.SetAutoReverse(0f);
    }

    private IEnumerator AfterRestart()
    {
        yield return new WaitForSecondsRealtime(1.3f);
        Shot("m0-auto-05-round2");
        yield return new WaitForSecondsRealtime(1.2f);
        try
        {
            File.WriteAllText(Path.Combine(_logsDir, "m0-auto-done.txt"),
                "runIndex=" + (_bridge == null ? 0 : _bridge.RunIndex) + "\n");
            Debug.Log("[M0LoopAuto] 自动跑测完成，runIndex=" + (_bridge == null ? 0 : _bridge.RunIndex));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[M0LoopAuto] 写完成标记失败：" + e.Message);
        }
        if (HasFlag(QuitFlag))
        {
            yield return new WaitForSecondsRealtime(0.8f);
            Application.Quit();
        }
    }

    private IEnumerator DelayedShot(string name, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        Shot(name);
    }

    private void Shot(string name)
    {
        string path = Path.Combine(_logsDir, name + ".png");
        ScreenCapture.CaptureScreenshot(path, 1);
        Debug.Log("[M0LoopAuto] 截图 " + path);
    }

    private static bool HasFlag(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == flag) return true;
        }
        return false;
    }
}