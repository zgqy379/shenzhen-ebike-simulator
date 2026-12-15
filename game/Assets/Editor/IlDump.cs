using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// 只读诊断：转储 OpenHarmony 扩展的 SDK 设置与 GetSdkVersion 的 IL 字符串。
public static class IlDump
{
    [MenuItem("Tools/Dump OpenHarmony SDK 诊断")]
    public static void Run()
    {
        var t = Type.GetType("UnityEditor.OpenHarmony.OpenHarmonySDKRoot, UnityEditor.OpenHarmony.Extensions");
        if (t == null) { Debug.LogError("[IL] OpenHarmonySDKRoot 类型未找到"); return; }
        Debug.Log("[IL] type " + t.FullName);
        foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            object v = null;
            try { v = f.GetValue(null); } catch { }
            Debug.Log("[IL] field " + f.Name + " = " + (v ?? "null"));
        }
        foreach (var pr in t.GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            object v = null;
            try { v = pr.GetValue(null); } catch { }
            Debug.Log("[IL] prop " + pr.Name + " = " + (v ?? "null"));
        }
        foreach (var mi in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            Debug.Log("[IL] method list " + mi.Name);
        foreach (var name in new[] { "GetSdkVersion" })
        {
            var m = t.GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (m == null) { Debug.LogWarning("[IL] 方法不存在 " + name); continue; }
            // 抽象方法与外部实现的方法没有方法体，GetMethodBody() 返回 null。
            var body = m.GetMethodBody();
            if (body == null) { Debug.LogWarning("[IL] 方法 " + name + " 没有方法体（抽象或外部实现）"); continue; }
            var il = body.GetILAsByteArray();
            if (il == null) { Debug.LogWarning("[IL] 方法 " + name + " 方法体为空"); continue; }
            Debug.Log("[IL] method " + name + " il bytes=" + il.Length);
            for (int i = 0; i < il.Length; i++)
            {
                if (il[i] == 0x72 && i + 4 < il.Length)
                {
                    int tok = BitConverter.ToInt32(il, i + 1);
                    try { Debug.Log("[IL] ldstr \"" + m.Module.ResolveString(tok) + "\""); i += 4; } catch { }
                }
                else if (il[i] == 0x28 && i + 4 < il.Length)
                {
                    int tok = BitConverter.ToInt32(il, i + 1);
                    try { var mem = m.Module.ResolveMember(tok); Debug.Log("[IL] call " + mem.DeclaringType?.Name + "." + mem.Name); i += 4; } catch { }
                }
            }
        }
        var hvigor = Type.GetType("UnityEditor.OpenHarmony.BuildHvigorProject, UnityEditor.OpenHarmony.Extensions");
        if (hvigor == null) { Debug.LogWarning("[IL] BuildHvigorProject 类型未找到"); return; }
        foreach (var name in new[] { "PrepareHvigorwTools", "GenerateHap" })
        {
            var m = hvigor.GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (m == null) { Debug.LogWarning("[IL] 方法不存在 " + name); continue; }
            var il = m.GetMethodBody().GetILAsByteArray();
            Debug.Log("[IL] hvigor method " + name + " il bytes=" + il.Length);
            for (int i = 0; i < il.Length; i++)
            {
                if (il[i] == 0x72 && i + 4 < il.Length)
                {
                    int tok = BitConverter.ToInt32(il, i + 1);
                    try { Debug.Log("[IL] hvigor ldstr \"" + m.Module.ResolveString(tok) + "\""); i += 4; } catch { }
                }
                else if (il[i] == 0x28 && i + 4 < il.Length)
                {
                    int tok = BitConverter.ToInt32(il, i + 1);
                    try { var mem = m.Module.ResolveMember(tok); Debug.Log("[IL] hvigor call " + mem.DeclaringType?.Name + "." + mem.Name); i += 4; } catch { }
                }
            }
        }
        DumpMethodsContaining(t.Assembly, "sdk.dir", "local.properties", "toolchains is not found", "OpenHarmony SDK not found");
        foreach (var ty in t.Assembly.GetTypes())
        {
            if (ty.Name.IndexOf("Root", StringComparison.OrdinalIgnoreCase) < 0 && ty.Name.IndexOf("SDKTools", StringComparison.OrdinalIgnoreCase) < 0) continue;
            Debug.Log("[ROOT-TYPE] " + ty.FullName);
            foreach (var f in ty.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                object v = null;
                try { if (f.IsStatic) v = f.GetValue(null); } catch { }
                Debug.Log("[ROOT-FIELD] " + f.Name + " static=" + f.IsStatic + " value=" + (v ?? "null"));
            }
            foreach (var pr in ty.GetProperties(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                Debug.Log("[ROOT-PROP] " + pr.Name + " static=" + (pr.GetGetMethod(true)?.IsStatic ?? false));
            object instance = null;
            try
            {
                var getInstance = Array.Find(ty.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic), m => m.Name == "GetInstance" && m.GetParameters().Length == 0);
                if (getInstance != null) instance = getInstance.Invoke(null, null);
            }
            catch (Exception e) { Debug.Log("[ROOT-VALUE] GetInstance 失败 " + e.InnerException?.Message); }
            foreach (var name in new[] { "GetRootDirectory", "Validate", "GetInstance", "GetSdkVersion", "GetDefaultDirectory", "GuessDirectory", "GetEmbeddedDirectory" })
            {
                MethodInfo[] methods;
                try { methods = ty.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                catch { continue; }
                foreach (var m in methods)
                {
                    if (m.Name != name) continue;
                    DumpMethod(m);
                    if (m.Name == "GetRootDirectory" && m.GetParameters().Length == 0)
                    {
                        try
                        {
                            var target = m.IsStatic ? null : instance;
                            if (target != null || m.IsStatic)
                                Debug.Log("[ROOT-VALUE] " + ty.Name + ".GetRootDirectory() = " + (m.Invoke(target, null) ?? "null"));
                        }
                        catch (Exception e) { Debug.Log("[ROOT-VALUE] " + ty.Name + ".GetRootDirectory 调用失败：" + e.InnerException?.Message); }
                    }
                }
            }
        }
        foreach (var full in new[] { "UnityEditor.OpenHarmony.LocalPropertiesConfiguration", "UnityEditor.OpenHarmony.CheckOpenHarmonySDK" })
        {
            var ty = t.Assembly.GetType(full);
            if (ty == null) continue;
            foreach (var m in ty.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (m.Name == "Execute") DumpMethod(m);
        }
        Debug.Log("[IL] 完成");
    }

    static void DumpMethod(MethodInfo m)
    {
        Debug.Log("[ROOT-METHOD] " + m.DeclaringType?.Name + "." + m.Name);
        MethodBody body;
        try { body = m.GetMethodBody(); } catch { return; }
        var il = body?.GetILAsByteArray();
        if (il == null) return;
        for (int i = 0; i + 4 < il.Length; i++)
        {
            if (il[i] != 0x72 && il[i] != 0x28 && il[i] != 0x6F) continue;
            try
            {
                int tok = BitConverter.ToInt32(il, i + 1);
                if (il[i] == 0x72) Debug.Log("[ROOT-STR] " + m.Module.ResolveString(tok));
                else
                {
                    var mem = m.Module.ResolveMember(tok);
                    if (mem != null) Debug.Log("[ROOT-CALL] " + (mem.DeclaringType != null ? mem.DeclaringType.FullName + "." : "") + mem.Name);
                }
            }
            catch { }
        }
    }

    // 扫描程序集内引用关键字符串的方法，输出其全部字符串与调用，用于确认 SDK 路径换算。
    static void DumpMethodsContaining(Assembly asm, params string[] needles)
    {
        foreach (var ty in asm.GetTypes())
        {
            MethodInfo[] methods;
            try { methods = ty.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
            catch { continue; }
            foreach (var m in methods)
            {
                MethodBody body;
                try { body = m.GetMethodBody(); } catch { continue; }
                if (body == null) continue;
                var il = body.GetILAsByteArray();
                if (il == null) continue;
                var strings = new System.Collections.Generic.List<string>();
                var calls = new System.Collections.Generic.List<string>();
                bool hit = false;
                for (int i = 0; i + 4 < il.Length; i++)
                {
                    if (il[i] != 0x72 && il[i] != 0x28 && il[i] != 0x6F) continue;
                    try
                    {
                        int tok = BitConverter.ToInt32(il, i + 1);
                        if (il[i] == 0x72)
                        {
                            var s = m.Module.ResolveString(tok);
                            if (s == null) continue;
                            strings.Add(s);
                            foreach (var n in needles)
                                if (s.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) hit = true;
                        }
                        else
                        {
                            var mem = m.Module.ResolveMember(tok);
                            if (mem != null) calls.Add((mem.DeclaringType != null ? mem.DeclaringType.Name + "." : "") + mem.Name);
                        }
                    }
                    catch { }
                }
                if (!hit) continue;
                Debug.Log("[SCAN] " + ty.FullName + "." + m.Name);
                foreach (var s in strings) Debug.Log("[SCAN-STR] " + s);
                foreach (var c in calls) Debug.Log("[SCAN-CALL] " + c);
            }
        }
    }
}
