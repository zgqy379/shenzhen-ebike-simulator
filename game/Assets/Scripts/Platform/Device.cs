using UnityEngine;

namespace SZDQ.Platform
{
    /// <summary>震动接口（手机上手柄震动、触觉反馈）。</summary>
    public interface IVibration
    {
        /// <summary>短震一下。</summary>
        void Vibrate();

        /// <summary>震一段时间（秒）。</summary>
        void Vibrate(float durationSeconds);
    }

    /// <summary>Unity 实现的震动（走 <c>Handheld.Vibrate</c>）。</summary>
    public sealed class UnityVibration : IVibration
    {
        public void Vibrate()
        {
#if UNITY_ANDROID || UNITY_IOS
            Handheld.Vibrate();
#endif
        }

        public void Vibrate(float durationSeconds)
        {
            // Unity 内置只有「短震」，长震需要手柄插件或平台 SDK；这里只保证不崩。
            if (durationSeconds > 0f) Vibrate();
        }
    }

    /// <summary>平台信息接口（设备、运行平台、是否编辑器）。</summary>
    public interface IPlatformInfo
    {
        /// <summary>设备型号（空串表示未知）。</summary>
        string DeviceModel { get; }
        /// <summary>平台名（Android / Windows / Editor…）。</summary>
        string PlatformName { get; }
        /// <summary>是否移动端。</summary>
        bool IsMobile { get; }
        /// <summary>是否在编辑器里跑。</summary>
        bool IsEditor { get; }
    }

    /// <summary>Unity 实现的平台信息。</summary>
    public sealed class UnityPlatformInfo : IPlatformInfo
    {
        public string DeviceModel
        {
            get { return SystemInfo.deviceModel ?? string.Empty; }
        }

        public string PlatformName
        {
            get { return Application.platform.ToString(); }
        }

        public bool IsMobile
        {
            get
            {
#if UNITY_ANDROID || UNITY_IOS || UNITY_OPENHARMONY
                return true;
#else
                return false;
#endif
            }
        }

        public bool IsEditor
        {
            get
            {
#if UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }
    }
}
