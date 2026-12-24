using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// P10 主菜单「见闻录与存档码」：在未进入城市模式时直接读写与城市模式同一份
/// persistentDataPath/city_best_p9.json，并复用 SZDQ1 校验/编解码口径。
/// </summary>
public static class MenuSaveStore
{
    public static string SavePath
    {
        get { return Path.Combine(Application.persistentDataPath, CityInteractionDirector.DefaultSaveName); }
    }

    public static P9BestFile Load()
    {
        P9BestFile b = new P9BestFile();
        try
        {
            if (!File.Exists(SavePath)) return Normalize(b);
            string json = File.ReadAllText(SavePath, Encoding.UTF8);
            P9BestFile parsed = JsonUtility.FromJson<P9BestFile>(json);
            return Normalize(parsed ?? b);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MenuP10] load save failed: " + e.Message);
            return Normalize(b);
        }
    }

    public static void Persist(P9BestFile b)
    {
        b = Normalize(b);
        try
        {
            string dir = Path.GetDirectoryName(SavePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(SavePath, JsonUtility.ToJson(b, true), new UTF8Encoding(false));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MenuP10] persist save failed: " + e.Message);
        }
    }

    public static string BuildCode(P9BestFile b)
    {
        b = Normalize(b);
        P9SavePayload p = new P9SavePayload
        {
            v = 1,
            c = b.chronicle,
            e = b.bestEnding ?? "",
            t = b.bestTime ?? "",
            ts = b.bestTimeSec,
            r = b.runs,
        };
        string json = JsonUtility.ToJson(p);
        string body = CityInteractionDirector.Base64UrlEncode(Encoding.UTF8.GetBytes(json));
        return "SZDQ1-" + body + "." + CityInteractionDirector.Checksum(body);
    }

    public static bool MergeCode(string raw, P9BestFile baseData, out P9BestFile merged, out string error)
    {
        merged = Normalize(baseData);
        error = "";
        try
        {
            string code = (raw ?? "").Trim();
            if (code.Length > 4096) { error = "存档码过长（上限 4096 字符）"; return false; }
            if (!code.StartsWith("SZDQ1-", StringComparison.Ordinal)) { error = "存档码格式不正确（应以 SZDQ1- 开头）"; return false; }
            int dot = code.LastIndexOf('.');
            if (dot <= 6 || dot >= code.Length - 1) { error = "存档码格式不正确（应以 SZDQ1- 开头）"; return false; }
            string body = code.Substring(6, dot - 6);
            string sum = code.Substring(dot + 1);
            if (body.Length == 0 || !string.Equals(CityInteractionDirector.Checksum(body), sum, StringComparison.Ordinal))
            {
                error = "存档码校验失败（可能复制不完整）";
                return false;
            }
            bool ok;
            byte[] bytes = CityInteractionDirector.Base64UrlDecode(body, out ok);
            if (!ok || bytes == null) { error = "存档码解析失败"; return false; }
            P9SavePayload p = JsonUtility.FromJson<P9SavePayload>(Encoding.UTF8.GetString(bytes));
            if (p == null || p.v != 1 || p.c == null) { error = "存档码版本不支持"; return false; }

            List<string> chron = new List<string>(merged.chronicle ?? new string[0]);
            for (int i = 0; i < p.c.Length && i < 200; i++)
            {
                string item = p.c[i];
                if (item == null) continue;
                item = item.Trim();
                if (item.Length > 60) item = item.Substring(0, 60);
                if (item.Length > 0 && !chron.Contains(item) && chron.Count < 200) chron.Add(item);
            }
            merged.chronicle = chron.ToArray();
            merged.runs = Mathf.Max(merged.runs, p.r);
            if (!string.IsNullOrEmpty(p.e) && (string.IsNullOrEmpty(merged.bestEnding) || p.e == "体面的一天"))
                merged.bestEnding = p.e.Length > 40 ? p.e.Substring(0, 40) : p.e;
            if (p.ts > 0 && (merged.bestTimeSec <= 0 || p.ts < merged.bestTimeSec))
            {
                merged.bestTimeSec = p.ts;
                merged.bestTime = string.IsNullOrEmpty(p.t) ? CityInteractionDirector.FormatClock(p.ts) : (p.t.Length > 8 ? p.t.Substring(0, 8) : p.t);
            }
            return true;
        }
        catch (Exception)
        {
            error = "存档码解析失败";
            return false;
        }
    }

    public static P9BestFile Normalize(P9BestFile b)
    {
        if (b == null) b = new P9BestFile();
        if (b.chronicle == null) b.chronicle = new string[0];
        if (b.bestEnding == null) b.bestEnding = "";
        // 三结局旧存档里的「普通的一天」统一归入七结局规则正式名「平凡的一天」
        if (b.bestEnding == "普通的一天") b.bestEnding = "平凡的一天";
        if (b.bestTime == null) b.bestTime = "";
        if (b.bestTimeSec < 0) b.bestTimeSec = 0;
        if (b.runs < 0) b.runs = 0;
        return b;
    }

    public static string SummaryLine(P9BestFile b)
    {
        b = Normalize(b);
        string best = string.IsNullOrEmpty(b.bestTime) ? "--:--" : b.bestTime;
        string ending = string.IsNullOrEmpty(b.bestEnding) ? "尚未收工" : b.bestEnding;
        return "已收工 " + b.runs + " 次 · 最佳 " + best + " · " + ending + " · 见闻 " + b.chronicle.Length + " 条";
    }
}