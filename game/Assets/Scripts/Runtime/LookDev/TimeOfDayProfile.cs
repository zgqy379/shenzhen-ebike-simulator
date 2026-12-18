using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 时段连续推进配置（W1 骨架）：16:00→21:00 五关键帧，口径迁移自 web/experiments/time-advance
/// 的 src/states.js（需求 9.3 时段锚点：17:30 黄金时刻 / 18:30 蓝调独立锚点 / 19:30 夜）。
///
/// 重要：除时段锚点本身来自需求 9.3 外，所有数值都是 **web 端视觉调校值的移植**，
/// 引擎侧实跑标定前一律按「待标定」处理（见 planning 文档 W1/W2）。
/// 资产由 WinLookDevSetup 生成：Resources/LookDev/WinTimeOfDay.asset。
/// </summary>
[CreateAssetMenu(fileName = "WinTimeOfDay", menuName = "SZDQ/Time Of Day Profile")]
public sealed class TimeOfDayProfile : ScriptableObject
{
    [Serializable]
    public sealed class Keyframe
    {
        public string label;
        public float hour;                 // 游戏时间（小时，浮点）
        public Material skybox;            // HDRI 全景天空盒（不可插值，按 u>=0.5 切换）
        public VolumeProfile volume;       // 后期参数（双 Volume 权重交叉淡化）
        public Vector3 sunEuler;           // 主光旋转（由 web sunDir 换算）
        public Color sunColor = Color.white;
        public float sunIntensity = 1f;
        public Color fogColor = Color.gray;
        public float fogDensity = 0.01f;
        public float ambientIntensity = 1f;
        public float reflectionIntensity = 1f;
        /// <summary>0=Skybox 1=Flat（夜用平直环境光抬暗部，程序化夜空 SH 太暗）</summary>
        public int ambientMode = 0;
        public Color ambientColor = Color.white;
    }

    public float startHour = 16f;
    public float endHour = 21f;
    /// <summary>1x = 1 游戏分钟 / 真实秒（与 web time-advance 同口径）。</summary>
    public float gameMinutesPerRealSecond = 1f;
    public List<Keyframe> keyframes = new List<Keyframe>();

    /// <summary>按时间取相邻两帧与插值系数（钳制到首尾帧）。</summary>
    public void Sample(float hour, out Keyframe from, out Keyframe to, out float u)
    {
        if (keyframes == null || keyframes.Count == 0)
        {
            from = null; to = null; u = 0f; return;
        }
        float t = Mathf.Clamp(hour, keyframes[0].hour, keyframes[keyframes.Count - 1].hour);
        int i = 0;
        while (i < keyframes.Count - 1 && t > keyframes[i + 1].hour) i++;
        from = keyframes[i];
        to = keyframes[Math.Min(i + 1, keyframes.Count - 1)];
        u = to.hour > from.hour ? Mathf.Clamp01((t - from.hour) / (to.hour - from.hour)) : 0f;
    }
}