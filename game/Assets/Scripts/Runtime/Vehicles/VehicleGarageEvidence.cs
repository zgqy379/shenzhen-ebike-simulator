using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// 载具车库自动取证驱动（仅命令行显式传 -garage-evidence=&lt;目录&gt; 时启用）。
/// 流程：打开车库 → 逐款应用并截图（10 张）→ 核对 RiderController 参数 → 确认出发写入存档 → 收起界面拍实机图 → 写 JSON 并退出。
/// 不抢焦点、不注入键鼠，完全走 VehicleGarage 公共 API 与 ScreenCapture。
/// </summary>
public sealed class VehicleGarageEvidence : MonoBehaviour
{
    public const string FlagPrefix = "-garage-evidence=";

    private string _dir;
    private readonly List<string> _shotNames = new List<string>();
    private readonly List<string> _checks = new List<string>();
    private readonly List<string> _errors = new List<string>();
    private readonly List<string> _ids = new List<string>();
    private readonly List<string> _names = new List<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string dir = ArgValue(FlagPrefix);
        if (string.IsNullOrEmpty(dir)) return;
        if (FindObjectOfType<VehicleGarageEvidence>() != null) return;
        GameObject go = new GameObject("[VehicleGarageEvidence]");
        DontDestroyOnLoad(go);
        VehicleGarageEvidence ev = go.AddComponent<VehicleGarageEvidence>();
        ev._dir = dir;
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        Directory.CreateDirectory(_dir);
        PlayerPrefs.DeleteKey(VehicleGarage.PrefKey);
        yield return new WaitForSecondsRealtime(1.0f);

        VehicleGarage garage = VehicleGarage.EnsureInstance();
        float wait = 0f;
        while (garage != null && garage.CatalogCount == 0 && wait < 3f)
        {
            wait += Time.unscaledDeltaTime;
            yield return null;
        }
        if (garage == null || garage.CatalogCount != 10)
        {
            _errors.Add("catalog_count=" + (garage == null ? -1 : garage.CatalogCount));
            Finish(false);
            yield break;
        }

        garage.ShowGarage();
        yield return new WaitForSecondsRealtime(0.9f);
        yield return Capture("01-garage-overview");

        bool allOk = true;
        for (int i = 0; i < garage.CatalogCount; i++)
        {
            bool ok = garage.ApplySelection(i, false, false);
            string verify = garage.VerifyAppliedState(i);
            if (!ok || !string.IsNullOrEmpty(verify)) allOk = false;
            _checks.Add(ok ? "ok" : ("fail:" + verify));
            _ids.Add(garage.AppliedId);
            _names.Add(garage.EntryAt(i).name);
            yield return new WaitForSecondsRealtime(0.30f);
            string shot = string.Format("{0:00}-{1}", i + 1, garage.AppliedId);
            yield return Capture(shot);
            Debug.Log(string.Format("[VehicleGarageEvidence] {0} id={1} apply={2} verify={3} accessories={4}",
                i + 1, garage.AppliedId, ok, string.IsNullOrEmpty(verify) ? "ok" : verify,
                VehicleAppearance.CountAccessoryRenderers(garage.EntryAt(i) == null ? null : FindPlayerVisual())));
        }

        // 体验「换上越野版 → 收起界面拍实机 → 切回标准版并保存」
        garage.HideGarage();
        bool offroadOk = garage.ApplySelection(9, false, false);
        if (!offroadOk) { allOk = false; _errors.Add("offroad_gameplay_apply_failed"); }
        yield return new WaitForSecondsRealtime(0.8f);
        yield return Capture("11-gameplay-offroad");

        bool finalOk = garage.ApplySelection(0, true, false);
        string finalVerify = garage.VerifyAppliedState(0);
        if (!finalOk || !string.IsNullOrEmpty(finalVerify)) allOk = false;
        yield return new WaitForSecondsRealtime(0.8f);
        yield return Capture("12-gameplay-standard");
        Debug.Log("[VehicleGarageEvidence] finalApply=" + finalOk + " verify=" + (string.IsNullOrEmpty(finalVerify) ? "ok" : finalVerify));

        bool savedOk = PlayerPrefs.GetString(VehicleGarage.PrefKey, string.Empty) == garage.AppliedId;
        if (!savedOk) _errors.Add("pref_not_saved");
        allOk = allOk && savedOk;

        // 给 ScreenCapture 留出落盘时间，再核对文件是否真的写出来了。
        yield return new WaitForSecondsRealtime(0.7f);
        for (int i = 0; i < _shotNames.Count; i++)
        {
            if (!File.Exists(Path.Combine(_dir, _shotNames[i] + ".png"))) _errors.Add("missing_shot:" + _shotNames[i]);
        }

        Finish(allOk && _errors.Count == 0);
    }

    private static Transform FindPlayerVisual()
    {
        RiderController rider = FindObjectOfType<RiderController>();
        return rider != null ? rider.visualRoot : null;
    }

    private IEnumerator Capture(string name)
    {
        string path = Path.Combine(_dir, name + ".png");
        ScreenCapture.CaptureScreenshot(path, 1);
        Debug.Log("[VehicleGarageEvidence] screenshot " + path);
        yield return new WaitForEndOfFrame();
        yield return null;
        yield return null;
        _shotNames.Add(name);
    }

    private void Finish(bool pass)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append("  \"pass\": ").Append(pass ? "true" : "false").Append(",\n");
        sb.Append("  \"generatedAt\": \"2026-12-19\",\n");
        sb.Append("  \"catalogCount\": ").Append(_ids.Count).Append(",\n");
        sb.Append("  \"savedPref\": \"").Append(Escape(PlayerPrefs.GetString(VehicleGarage.PrefKey, string.Empty))).Append("\",\n");
        sb.Append("  \"ids\": [");
        for (int i = 0; i < _ids.Count; i++) sb.Append(i == 0 ? "" : ", ").Append("\"").Append(Escape(_ids[i])).Append("\"");
        sb.Append("],\n  \"names\": [");
        for (int i = 0; i < _names.Count; i++) sb.Append(i == 0 ? "" : ", ").Append("\"").Append(Escape(_names[i])).Append("\"");
        sb.Append("],\n  \"applyChecks\": [");
        for (int i = 0; i < _checks.Count; i++) sb.Append(i == 0 ? "" : ", ").Append("\"").Append(Escape(_checks[i])).Append("\"");
        sb.Append("],\n  \"shots\": [");
        for (int i = 0; i < _shotNames.Count; i++) sb.Append(i == 0 ? "" : ", ").Append("\"").Append(Escape(_shotNames[i])).Append(".png\"");
        sb.Append("],\n  \"errors\": [");
        for (int i = 0; i < _errors.Count; i++) sb.Append(i == 0 ? "" : ", ").Append("\"").Append(Escape(_errors[i])).Append("\"");
        sb.Append("]\n}\n");
        try
        {
            File.WriteAllText(Path.Combine(_dir, "garage-evidence.json"), sb.ToString(), new UTF8Encoding(false));
        }
        catch (Exception e)
        {
            Debug.LogError("[VehicleGarageEvidence] 写 JSON 失败：" + e.Message);
        }
        Debug.Log("[VehicleGarageEvidence] DONE pass=" + pass + " shots=" + _shotNames.Count + " errors=" + _errors.Count);
        StartCoroutine(QuitSoon(pass));
    }

    private IEnumerator QuitSoon(bool pass)
    {
        yield return new WaitForSecondsRealtime(0.8f);
        Application.Quit(pass ? 0 : 3);
    }

    private static string Escape(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    private static string ArgValue(string prefix)
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args == null) return null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != null && args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string v = args[i].Substring(prefix.Length).Trim('"');
                if (v.Length > 0) return v;
            }
        }
        return null;
    }
}