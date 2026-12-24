using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// r8 手感与电机声包内标定探针（仅在显式传入 -feel-motor-probe=&lt;outDir&gt; 时启动，对正常玩家与构建零影响）。
/// 在 M0Demo 场景中驱动真实 RiderController / MotorSound，对标需求 5.3 硬指标与验收标准 2.5 / 2.6：
///   1) 0→20 km/h 加速时间（4.5s ±15%）与最高速度硬上限（25 km/h 不破限）；
///   2) 20 km/h 干地制动距离（3.2m ±15%）、小雨湿滑 ×1.2、暴雨湿滑 ×1.4（实测干/湿比值）；
///   3) 低速满舵最小转弯半径（1.8m ±10%）与 15 km/h 满舵最大倾角（18° ±2°）；
///   4) 通过 MotorSound.ProbePcmTap 录制引擎音频线程实时输出的 PCM（10/15/20/25 km/h 四稳态），供外部 FFT 频谱核验。
/// 标定隔离说明：标定期间临时禁用 M0EventRideBridge 事件弹窗与背景 AICruiser 车流，避免弹窗/追尾干扰单车物理标定；
///   转弯/倾角测试 10s 内临时禁用骑手自身 Collider 防止环境碰撞打断纯运动学横摆（Y 由 FreezePositionY 锁定），结束后立即恢复。
/// </summary>
public sealed class FeelMotorProbe : MonoBehaviour
{
    private string _dir;
    private RiderController _rider;
    private MotorSound _motor;
    private M0EventRideBridge _bridge;
    private readonly List<AICruiser> _disabledAi = new List<AICruiser>();
    private readonly List<Collider> _disabledCols = new List<Collider>();
    private float _simTime;
    private bool _recActive;
    private float[] _pcmBuf = new float[262144];
    private int _pcmCount;
    private int _pcmChannels = 2;
    private readonly object _pcmLock = new object();
    private readonly List<string> _caseJson = new List<string>();
    private readonly List<string> _audioJson = new List<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string dir = null;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != null && args[i].StartsWith("-feel-motor-probe=", StringComparison.Ordinal))
                dir = args[i].Substring("-feel-motor-probe=".Length);
        }
        if (string.IsNullOrEmpty(dir)) return;
        GameObject go = new GameObject("[FeelMotorProbe]");
        go.AddComponent<FeelMotorProbe>().Init(dir);
    }

    private void Init(string dir)
    {
        _dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(_dir);
    }

    private void FixedUpdate()
    {
        if (Time.timeScale > 0.01f) _simTime += Time.fixedDeltaTime;
        M0Input.InputLocked = false;
    }

    private void LateUpdate()
    {
        // 防呆：任何车库/菜单逻辑若意外改动时间缩放，每帧末强制恢复，保证下一物理帧 FixedUpdate 正常推进
        Time.timeScale = 1f;
        M0Input.InputLocked = false;
    }

    private void PcmTap(float[] data, int channels)
    {
        lock (_pcmLock)
        {
            if (!_recActive || data == null) return;
            int n = Mathf.Min(data.Length, _pcmBuf.Length - _pcmCount);
            if (n <= 0) return;
            Array.Copy(data, 0, _pcmBuf, _pcmCount, n);
            _pcmCount += n;
            _pcmChannels = Mathf.Max(1, channels);
        }
    }

    private static string F(float v, int digits = 3)
    {
        return v.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    private static string Q(string s)
    {
        if (s == null) return "\"\"";
        return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private void Log(string msg)
    {
        Debug.Log("[FeelMotorProbe] " + msg);
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        Time.timeScale = 1f;
        foreach (VehicleGarage vg in FindObjectsOfType<VehicleGarage>(true))
        {
            if (vg == null) continue;
            vg.HideGarage();
            vg.SetUiLocked(false);
            vg.SetInlinePreviewActive(false);
            vg.enabled = false;
        }
        GameMenuController gmc0 = FindObjectOfType<GameMenuController>();
        if (gmc0 != null) { gmc0.ClosePause(); gmc0.ClosePanel(); }
        M0Input.InputLocked = false;
        Time.timeScale = 1f;
        float w0 = Time.realtimeSinceStartup;
        while (_rider == null && Time.realtimeSinceStartup - w0 < 40f)
        {
            _rider = FindObjectOfType<RiderController>();
            if (_rider == null) yield return new WaitForSecondsRealtime(0.25f);
        }
        if (_rider == null)
        {
            WriteResult(false, "no RiderController found");
            Application.Quit(2);
            yield break;
        }
        _motor = FindObjectOfType<MotorSound>();
        if (_motor == null) _motor = _rider.GetComponentInChildren<MotorSound>();
        if (_motor != null)
        {
            _motor.volumeGain = 1f;
            _motor.rider = _rider;
            _motor.enabled = true;
        }
        _bridge = FindObjectOfType<M0EventRideBridge>();
        if (_bridge != null) _bridge.enabled = false;

        // 临时隔离背景 AI 车流，避免追尾/顶车干扰标定。
        AICruiser[] ais = FindObjectsOfType<AICruiser>(true);
        for (int i = 0; i < ais.Length; i++)
        {
            if (ais[i] != null && ais[i].gameObject.activeSelf)
            {
                ais[i].gameObject.SetActive(false);
                _disabledAi.Add(ais[i]);
            }
        }

        yield return new WaitForSecondsRealtime(0.8f);
        float baseY = _rider.transform.position.y;
        Log("RIDER READY pos=" + _rider.transform.position + " baseY=" + baseY + " motor=" + (_motor != null));

        // ---- 1. 0->20 km/h 加速 + 最高车速硬上限 ----
        yield return PlaceAndStop(4.4f, 6f, baseY);
        yield return DriveFor(0.2f, 0f, 1f, 0f);
        float t0 = _simTime;
        float art0 = Time.realtimeSinceStartup;
        float t20 = -1f;
        float zStartAccel = _rider.transform.position.z;
        float maxSpeedDuringAccel = 0f;
        float distAt20 = 0f;
        _rider.SetAutoDrive(true, 1f, 0f, 0f);
        while (_simTime - t0 < 12f && Time.realtimeSinceStartup - art0 < 22f)
        {
            yield return new WaitForFixedUpdate();
            float sp = _rider.SpeedKmh;
            if (sp > maxSpeedDuringAccel) maxSpeedDuringAccel = sp;
            if (t20 < 0f && sp >= 20f)
            {
                t20 = _simTime - t0;
                distAt20 = _rider.transform.position.z - zStartAccel;
                yield return Shot("feel-01-加速20kmh.png");
            }
            if (_rider.transform.position.z - zStartAccel > 90f) break;
        }
        _rider.SetAutoDrive(false, 0f, 0f, 0f);
        float topSpeedRun = maxSpeedDuringAccel;
        bool accelOk = t20 >= 3.825f && t20 <= 5.175f;
        bool topOk = topSpeedRun >= 24.5f && topSpeedRun <= 25.001f;
        _caseJson.Add("{\"id\":\"accel_top\",\"t0to20Sec\":" + F(t20) + ",\"distAt20M\":" + F(distAt20) + ",\"topSpeedKmh\":" + F(topSpeedRun)
            + ",\"maxSpeedCap25Ok\":" + (topOk ? "true" : "false") + ",\"pass\":" + (accelOk && topOk ? "true" : "false") + "}");
        Log("ACCEL t20=" + F(t20) + "s top=" + F(topSpeedRun) + "km/h ok=" + (accelOk && topOk));

        // ---- 2. 制动距离：干地 / 小雨 1.2 / 暴雨 1.4 ----
        float brakeDry = -1f, brakeLight = -1f, brakeHeavy = -1f, v0Dry = 0f, v0Light = 0f, v0Heavy = 0f;
        float[] wets = { 1.0f, 1.2f, 1.4f };
        string[] names = { "brakeDry20", "brakeLightRain20", "brakeHeavyRain20" };
        string[] shotNames = { "", "", "feel-02-湿滑系数1.4制动中.png" };
        for (int i = 0; i < wets.Length; i++)
        {
            _rider.SetWetness(1f);
            _rider.SetEnvironmentWetness(wets[i]);
            yield return PlaceAndStop(4.4f, 8f, baseY);
            yield return DriveFor(0.2f, 0f, 1f, 0f);
            _rider.SetAutoDrive(true, 1f, 0f, 0f);
            float wt = 0f;
            float wrt0 = Time.realtimeSinceStartup;
            while (_rider.SpeedKmh < 20.0f && wt < 10f && Time.realtimeSinceStartup - wrt0 < 20f)
            {
                yield return new WaitForFixedUpdate();
                wt += Time.fixedDeltaTime;
            }
            float v0 = _rider.SpeedKmh;
            float z0 = _rider.transform.position.z;
            float d0 = _rider.DistanceMeters;
            float bt0 = _simTime;
            float brt0 = Time.realtimeSinceStartup;
            _rider.SetAutoDrive(true, 0f, 1f, 0f);
            if (i == 2) yield return Shot(shotNames[i]);
            while (_rider.SpeedKmh > 0.01f && _simTime - bt0 < 10f && Time.realtimeSinceStartup - brt0 < 15f)
            {
                yield return new WaitForFixedUpdate();
            }
            float dist = _rider.transform.position.z - z0;
            float odoDist = _rider.DistanceMeters - d0;
            _rider.SetAutoDrive(false, 0f, 0f, 0f);
            if (i == 0) { brakeDry = dist; v0Dry = v0; }
            if (i == 1) { brakeLight = dist; v0Light = v0; }
            if (i == 2) { brakeHeavy = dist; v0Heavy = v0; }
            float decel = v0 > 0.1f && dist > 0.01f ? Mathf.Pow(v0 / 3.6f, 2f) / (2f * dist) : 0f;
            _caseJson.Add("{\"id\":" + Q(names[i]) + ",\"wetMul\":" + F(wets[i], 2) + ",\"v0Kmh\":" + F(v0, 3)
                + ",\"stopDistM\":" + F(dist, 3) + ",\"odoDeltaM\":" + F(odoDist, 3) + ",\"decelMps2\":" + F(decel, 3) + "}");
            Log("BRAKE " + names[i] + " v0=" + F(v0) + " dist=" + F(dist) + "m decel=" + F(decel));
        }
        _rider.SetWetness(1f);
        _rider.SetEnvironmentWetness(1f);
        float ratioLight = brakeDry > 0.01f ? brakeLight / brakeDry : 0f;
        float ratioHeavy = brakeDry > 0.01f ? brakeHeavy / brakeDry : 0f;
        bool dryPass = brakeDry >= 2.72f && brakeDry <= 3.68f;
        bool lightPass = ratioLight >= 1.12f && ratioLight <= 1.28f;
        bool heavyPass = ratioHeavy >= 1.32f && ratioHeavy <= 1.48f;
        _caseJson.Add("{\"id\":\"wet_brake_ratios\",\"lightVsDry\":" + F(ratioLight) + ",\"heavyVsDry\":" + F(ratioHeavy)
            + ",\"dryPass\":" + (dryPass ? "true" : "false") + ",\"lightPass\":" + (lightPass ? "true" : "false")
            + ",\"heavyPass\":" + (heavyPass ? "true" : "false") + "}");

        // ---- 3. 最小转弯半径（低速 6km/h 满舵）与最大倾角（15km/h 满舵） ----
        SetOwnCollidersEnabled(false);
        float radiusMin = 0f;
        {
            yield return PlaceAndStop(4.4f, 30f, baseY);
            // 定速巡航到 6 km/h
            yield return CruiseSpeed(6f, 1.2f, 0f);
            float sumYawRad = 0f;
            float sumPath = 0f;
            Vector3 prevP = _rider.transform.position;
            float prevYaw = _rider.transform.eulerAngles.y;
            float st0 = _simTime;
            float srt0 = Time.realtimeSinceStartup;
            float lastSpd = 0f;
            while (_simTime - st0 < 7.0f && Time.realtimeSinceStartup - srt0 < 20f)
            {
                float sp = _rider.SpeedKmh;
                float th = Mathf.Clamp01(0.42f + (6f - sp) * 0.45f);
                float br = sp > 6.4f ? Mathf.Clamp01((sp - 6.4f) * 0.5f) : 0f;
                _rider.SetAutoDrive(true, th, br, 1f);
                yield return new WaitForFixedUpdate();
                float curYaw = _rider.transform.eulerAngles.y;
                Vector3 curP = _rider.transform.position;
                if (_simTime - st0 > 1.5f)
                {
                    sumYawRad += Mathf.Abs(Mathf.DeltaAngle(prevYaw, curYaw)) * Mathf.Deg2Rad;
                    float dx = curP.x - prevP.x, dz = curP.z - prevP.z;
                    sumPath += Mathf.Sqrt(dx * dx + dz * dz);
                    lastSpd = sp;
                }
                prevYaw = curYaw;
                prevP = curP;
            }
            radiusMin = sumYawRad > 0.01f ? sumPath / sumYawRad : 0f;
            _rider.SetAutoDrive(false, 0f, 0f, 0f);
            _caseJson.Add("{\"id\":\"minTurnRadius\",\"targetSpeedKmh\":6.0,\"measuredSpeedKmh\":" + F(lastSpd)
                + ",\"pathM\":" + F(sumPath) + ",\"yawDegTotal\":" + F(sumYawRad * Mathf.Rad2Deg, 2)
                + ",\"turnRadiusM\":" + F(radiusMin) + ",\"pass\":" + (radiusMin >= 1.62f && radiusMin <= 1.98f ? "true" : "false") + "}");
            Log("TURN R=" + F(radiusMin) + "m path=" + F(sumPath) + " yawDeg=" + F(sumYawRad * Mathf.Rad2Deg, 1));
        }

        float maxLean15 = 0f;
        {
            yield return PlaceAndStop(4.4f, 30f, baseY);
            yield return CruiseSpeed(15f, 2.2f, 0f);
            float lt0 = _simTime;
            float lrt0 = Time.realtimeSinceStartup;
            while (_simTime - lt0 < 5f && Time.realtimeSinceStartup - lrt0 < 15f)
            {
                float sp = _rider.SpeedKmh;
                float th = Mathf.Clamp01(0.42f + (15f - sp) * 0.35f);
                float br = sp > 15.4f ? Mathf.Clamp01((sp - 15.4f) * 0.5f) : 0f;
                _rider.SetAutoDrive(true, th, br, 1f);
                yield return new WaitForFixedUpdate();
                if (_simTime - lt0 > 1.2f && Mathf.Abs(_rider.LeanAngleDeg) > maxLean15) maxLean15 = Mathf.Abs(_rider.LeanAngleDeg);
                if (Mathf.Abs(_simTime - lt0 - 2.5f) < Time.fixedDeltaTime * 0.6f)
                {
                    yield return Shot("feel-03-满舵18度倾角.png");
                }
            }
            _rider.SetAutoDrive(false, 0f, 0f, 0f);
            _caseJson.Add("{\"id\":\"maxLean\",\"targetSpeedKmh\":15.0,\"maxLeanDeg\":" + F(maxLean15)
                + ",\"pass\":" + (maxLean15 >= 16f && maxLean15 <= 18.1f ? "true" : "false") + "}");
            Log("LEAN maxLean15=" + F(maxLean15));
        }
        SetOwnCollidersEnabled(true);

        // ---- 4. 电机声引擎内实时 PCM 采集（四稳态车速） ----
        // 探针测量改进（不修改 MotorSound 任何合成参数与 RiderController 物理参数）：
        // 1) 用 BoxCast 在候选车道自动选一段前方 >=70m 无碰撞体遮挡的干净直线路段作为四档统一起点；
        // 2) 采样段临时关闭城市街墙减速保护 obstacleSlowdownEnabled 与道路边界钳制（采样后立即恢复），杜绝擦碰减速带/护栏干扰速度；
        // 3) 每档静止 Teleport 复位后按 P 控制器闭环加速，必须满足 |v-target|<=0.45km/h 连续保持 0.8s 物理时间才判定进入稳态；
        // 4) 进入稳态后录制 2.0s PCM，期间仍每物理步闭环维持目标车速，保证 avgSpeedKmh 单调且贴近 10/15/20/25。
        float[] targets = { 10f, 15f, 20f, 25f };
        int sr = AudioSettings.outputSampleRate;
        bool prevClampBounds = _rider.clampToBounds;
        bool prevObstacleSlow = _rider.obstacleSlowdownEnabled;
        _rider.clampToBounds = false;
        _rider.obstacleSlowdownEnabled = false;

        float laneX = 4.4f;
        float laneZ = 6f;
        bool foundLane = false;
        float[] candXs = { 4.4f, 3.6f, 5.2f, 2.8f, 6.0f };
        for (int ci = 0; ci < candXs.Length && !foundLane; ci++)
        {
            for (float zTry = 4f; zTry <= 44f; zTry += 4f)
            {
                Vector3 origin = new Vector3(candXs[ci], baseY + 0.65f, zTry);
                Vector3 halfExt = new Vector3(0.35f, 0.5f, 0.5f);
                // Ignore rider's own colliders by starting raycast after own collider via RaycastAll filtering
                RaycastHit[] hits = Physics.BoxCastAll(origin, halfExt, Vector3.forward, Quaternion.identity, 70f, ~0, QueryTriggerInteraction.Ignore);
                bool blocked = false;
                for (int hi = 0; hi < hits.Length; hi++)
                {
                    Collider hc = hits[hi].collider;
                    if (hc == null) continue;
                    if (hc.transform == _rider.transform || hc.transform.IsChildOf(_rider.transform)) continue;
                    if (hits[hi].distance < 0.05f && hits[hi].point == Vector3.zero) continue; // initial overlap with own box is already filtered by IsChildOf
                    blocked = true;
                    break;
                }
                if (!blocked)
                {
                    laneX = candXs[ci];
                    laneZ = zTry;
                    foundLane = true;
                    break;
                }
            }
        }
        Log("PCM LANE SELECT found=" + foundLane + " x=" + F(laneX, 2) + " z=" + F(laneZ, 2) + " baseY=" + F(baseY, 3));

        for (int i = 0; i < targets.Length; i++)
        {
            float target = targets[i];
            yield return PlaceAndStop(laneX, laneZ, baseY);
            _rider.clampToBounds = false;
            _rider.obstacleSlowdownEnabled = false;
            _rider.lateralClampEnabled = false;
            _rider.SetSectionRule(0f, false, false);
            _rider.SetWetness(1f);
            _rider.SetEnvironmentWetness(1f);

            // Closed-loop acceleration to steady speed
            float stSim0 = _simTime;
            float stRt0 = Time.realtimeSinceStartup;
            float stableSec = 0f;
            bool reachedSteady = false;
            float lastTh = 0.42f;
            while (_simTime - stSim0 < 11f && Time.realtimeSinceStartup - stRt0 < 30f)
            {
                Time.timeScale = 1f;
                float sp = _rider.SpeedKmh;
                lastTh = Mathf.Clamp01(0.42f + (target - sp) * 0.5f);
                float br = sp > target + 0.5f ? Mathf.Clamp01((sp - target) * 0.4f) : 0f;
                _rider.SetAutoDrive(true, lastTh, br, 0f);
                if (Mathf.Abs(sp - target) <= 0.45f)
                {
                    stableSec += Time.fixedDeltaTime;
                    if (stableSec >= 0.8f) { reachedSteady = true; break; }
                }
                else
                {
                    stableSec = 0f;
                }
                yield return new WaitForFixedUpdate();
            }

            // Record PCM while maintaining target speed each physics step
            lock (_pcmLock) { _pcmCount = 0; }
            if (_motor != null)
            {
                _motor.SetSpeedAndLoad(riderSpeedSafe(), _rider.DriveLoad01);
            }
            MotorSound.ProbePcmTap = PcmTap;
            lock (_pcmLock) { _recActive = true; }
            float rt0 = Time.realtimeSinceStartup;
            float spdSum = 0f;
            float whineSum = 0f;
            float spdMin = 999f;
            float spdMax = -1f;
            int spdN = 0;
                        while (Time.realtimeSinceStartup - rt0 < 2.0f)
            {
                Time.timeScale = 1f;
                float sp = _rider.SpeedKmh;
                float th = Mathf.Clamp01(0.42f + (target - sp) * 0.5f);
                float br = sp > target + 0.5f ? Mathf.Clamp01((sp - target) * 0.4f) : 0f;
                _rider.SetAutoDrive(true, th, br, 0f);
                spdSum += sp;
                whineSum += _motor != null ? _motor.CurrentWhineHz : 0f;
                if (sp < spdMin) spdMin = sp;
                if (sp > spdMax) spdMax = sp;
                spdN++;
                yield return new WaitForFixedUpdate();
            }
            int pcmN;
            int chans;
            lock (_pcmLock)
            {
                _recActive = false;
                pcmN = _pcmCount;
                chans = _pcmChannels;
            }
            MotorSound.ProbePcmTap = null;
            _rider.SetAutoDrive(false, 0f, 0f, 0f);
            float avgSpd = spdN > 0 ? spdSum / spdN : target;
            float avgWhine = spdN > 0 ? whineSum / spdN : 0f;
            string fname = "motor-" + ((int)target).ToString(CultureInfo.InvariantCulture) + "kmh.f32";
            string fpath = Path.Combine(_dir, fname);
            using (FileStream fs = new FileStream(fpath, FileMode.Create, FileAccess.Write))
            {
                byte[] raw = new byte[pcmN * 4];
                Buffer.BlockCopy(_pcmBuf, 0, raw, 0, pcmN * 4);
                fs.Write(raw, 0, raw.Length);
            }
            if (i == 3) yield return Shot("feel-04-25kmh电机声实测.png");
            _audioJson.Add("{\"targetKmh\":" + F(target, 1) + ",\"avgSpeedKmh\":" + F(avgSpd) + ",\"avgWhineHz\":" + F(avgWhine, 2)
                + ",\"spdMinKmh\":" + F(spdMin) + ",\"spdMaxKmh\":" + F(spdMax)
                + ",\"reachedSteadyBeforeRecord\":" + (reachedSteady ? "true" : "false")
                + ",\"file\":" + Q(fname) + ",\"floatCount\":" + pcmN + ",\"channels\":" + chans
                + ",\"sampleRate\":" + sr + ",\"durationSec\":" + F(pcmN / (float)Mathf.Max(1, chans * sr), 3) + "}");
            Log("PCM " + target + "km/h avgSpd=" + F(avgSpd) + " range=[" + F(spdMin) + "," + F(spdMax) + "] steady=" + reachedSteady + " dur=" + F(pcmN / (float)Mathf.Max(1, chans * sr), 2) + "s");
        }

        _rider.clampToBounds = prevClampBounds;
        _rider.obstacleSlowdownEnabled = prevObstacleSlow;

        // 恢复环境（进程即将退出，恢复仅作整洁）
        for (int i = 0; i < _disabledAi.Count; i++) if (_disabledAi[i] != null) _disabledAi[i].gameObject.SetActive(true);
        if (_bridge != null) _bridge.enabled = true;

        bool allOk = accelOk && topOk && dryPass && lightPass && heavyPass
            && radiusMin >= 1.62f && radiusMin <= 1.98f && maxLean15 >= 16f && maxLean15 <= 18.1f
            && _motor != null;
        WriteResult(allOk, null);
        Debug.Log("[FeelMotorProbe] DONE pass=" + allOk);
        yield return new WaitForSecondsRealtime(0.6f);
        Application.Quit(allOk ? 0 : 1);
    }

    private float riderSpeedSafe()
    {
        return _rider != null ? _rider.SpeedKmh : 0f;
    }

    private void SetOwnCollidersEnabled(bool on)
    {
        Collider[] cols = _rider.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < cols.Length; i++)
        {
            if (cols[i] == null) continue;
            if (on)
            {
                if (_disabledCols.Contains(cols[i])) cols[i].enabled = true;
            }
            else
            {
                if (cols[i].enabled) { cols[i].enabled = false; _disabledCols.Add(cols[i]); }
            }
        }
        if (on) _disabledCols.Clear();
    }

    private IEnumerator CruiseSpeed(float target, float seconds, float steer)
    {
        float c0 = _simTime;
        float rt0 = Time.realtimeSinceStartup;
        while (_simTime - c0 < seconds && Time.realtimeSinceStartup - rt0 < seconds * 5f + 4f)
        {
            Time.timeScale = 1f;
            float sp = _rider.SpeedKmh;
            float th = Mathf.Clamp01(0.42f + (target - sp) * 0.4f);
            float br = sp > target + 0.4f ? Mathf.Clamp01((sp - target) * 0.5f) : 0f;
            _rider.SetAutoDrive(true, th, br, steer);
            yield return new WaitForFixedUpdate();
        }
    }

    private IEnumerator DriveFor(float seconds, float th, float br, float st)
    {
        float d0 = _simTime;
        float rt0 = Time.realtimeSinceStartup;
        _rider.SetAutoDrive(true, th, br, st);
        while (_simTime - d0 < seconds && Time.realtimeSinceStartup - rt0 < seconds * 5f + 4f)
        {
            Time.timeScale = 1f;
            yield return new WaitForFixedUpdate();
        }
        _rider.SetAutoDrive(false, 0f, 0f, 0f);
    }

    private IEnumerator SafeFixedFrames(int n)
    {
        float end = Time.realtimeSinceStartup + 4f;
        for (int i = 0; i < n && Time.realtimeSinceStartup < end; i++)
        {
            Time.timeScale = 1f;
            yield return new WaitForFixedUpdate();
        }
    }

    private IEnumerator PlaceAndStop(float x, float z, float y)
    {
        Time.timeScale = 1f;
        _rider.SetSectionRule(0f, false, true);
        _rider.lateralClampEnabled = false;
        _rider.SetWetness(1f);
        _rider.Teleport(new Vector3(x, y, z), Quaternion.identity);
        yield return SafeFixedFrames(6);
        yield return new WaitForSecondsRealtime(0.05f);
    }

    private IEnumerator Shot(string name)
    {
        string p = Path.Combine(_dir, name);
        ScreenCapture.CaptureScreenshot(p);
        yield return new WaitForSecondsRealtime(0.5f);
        Log("shot " + p);
    }

    private void WriteResult(bool pass, string err)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append("  \"pass\": ").Append(pass ? "true" : "false").Append(",\n");
        if (err != null) sb.Append("  \"error\": ").Append(Q(err)).Append(",\n");
        sb.Append("  \"generatedBy\": \"FeelMotorProbe (in-package runtime physics & OnAudioFilterRead PCM)\",\n");
        sb.Append("  \"sampleRate\": ").Append(AudioSettings.outputSampleRate).Append(",\n");
        sb.Append("  \"environmentIsolation\": \"During lab calibration only: M0EventRideBridge disabled, AICruiser background traffic hidden; collider disabled only during radius/lean runs (FreezePositionY preserved). All physics formulas execute unmodified RiderController.FixedUpdate.\"\n");
        sb.Append(",\n  \"cases\": [\n    ").Append(string.Join(",\n    ", _caseJson.ToArray())).Append("\n  ],\n");
        sb.Append("  \"motorPcm\": [\n    ").Append(string.Join(",\n    ", _audioJson.ToArray())).Append("\n  ]\n");
        sb.Append("}\n");
        File.WriteAllText(Path.Combine(_dir, "feel-motor-probe.json"), sb.ToString(), new UTF8Encoding(false));
    }
}
