using System.Collections.Generic;

namespace SZDQ.RulesCore
{
    /// <summary>Windows City 主线路段区间定义（来自 Config/Rules/city_sections.json）。</summary>
    public sealed class ZoneDef
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string RoadScope = string.Empty;
        public string Hint = string.Empty;
        public string Pool = "S3";
        public float StartM;
        public float EndM;
        public float LimitKmh = 25f;
        public float IntervalMinSec = 30f;
        public float IntervalMaxSec = 42f;
        public bool Push;
        public bool Narrow;
    }

    public sealed class MainlineTuning
    {
        public float HardMaxSpeedKmh = 25f;
        public float PushWalkSpeedKmh = 4f;
        public float BatteryStartPercent = 40f;
        public float BatteryEcoThreshold = 15f;
        public float BatteryEcoSpeedLimitKmh = 15f;
        public int SwapCostYuan = 8;
        public int NonFineWalletFloorYuan = 0;
        public float CorridorMinLateral = -3.5f;
        public float CorridorMaxLateral = 11f;
        public float NarrowMinLateral = 4.2f;
        public float NarrowMaxLateral = 5.9f;
        public float WeatherDurationSec = 240f;
        public float MotorLaneLateralThreshold = 3.8f;
        public float ViolationTriggerSec = 2f;
        public float ViolationCooldownSec = 70f;
        public float RepeatLaneCooldownSec = 55f;
        public float ReverseTriggerSec = 2f;
        public float ReverseCooldownSec = 80f;
        public float FirstEventDelaySec = 20f;
        public readonly HashSet<string> RainOnlyIds = new HashSet<string>(System.StringComparer.Ordinal);
        public readonly HashSet<string> ClearOnlyIds = new HashSet<string>(System.StringComparer.Ordinal);
        public readonly HashSet<string> PoolSkipIds = new HashSet<string>(System.StringComparer.Ordinal);
    }

    /// <summary>分支后果数值。status 是完整心态增量；crash 只额外计摔车次数与刹停，不重复扣心态。</summary>
    public sealed class OutcomeDef
    {
        public int StatusDelta;
        public int WalletDelta;
        public int TimeSeconds;
        public int BatteryDelta;
        public bool HasBatterySet;
        public float BatterySet;
        public bool Spend;
        public bool FineExplicit;
        public bool HasFineExplicit;
        public bool CrashExplicit;
        public bool HasCrashExplicit;
        public float CrashRisk;
        public float FineRisk;
        public int FineWalletFallback = -50;
        public bool HasWalletRange;
        public int WalletRangeMin;
        public int WalletRangeMax;
        public string Kind = "info";
        public string Text = string.Empty;
        public string Chronicle = string.Empty;
        public string Visual = string.Empty;
        public string WeatherAfter = string.Empty;
        public string Source = string.Empty;

        public bool IsCrash
        {
            get { return HasCrashExplicit ? CrashExplicit : Visual == "crash"; }
        }

        public bool IsFine
        {
            get { return HasFineExplicit ? FineExplicit : (WalletDelta < 0 && !Spend); }
        }
    }

    public sealed class ChoiceDef
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Consequence = string.Empty;
    }

    public sealed class MicroResponseDef
    {
        public string Id = string.Empty;
        public string Action = string.Empty;
        public string Text = string.Empty;
        public string SubtitleMonologue = string.Empty;
        public string CameraFeedback = string.Empty;
        public string SfxFeedback = string.Empty;
        public bool AffectsOutcome;
    }

    public sealed class SessionEventDef
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Category = string.Empty;
        public string CategoryLabel = string.Empty;
        public string Subtitle = string.Empty;
        public float DurationSec = 6f;
        public bool HasChoices;
        public bool IsM1;
        public readonly List<ChoiceDef> Choices = new List<ChoiceDef>();
        public readonly List<OutcomeDef> Outcomes = new List<OutcomeDef>();
        public readonly List<MicroResponseDef> MicroResponses = new List<MicroResponseDef>();
    }

    /// <summary>一次微应对的纯反馈输出（W4 / ES-005）：不含任何数值后果，钱包/心态/时钟增量恒为 0。</summary>
    public sealed class MicroResponseResult
    {
        public string EventId = string.Empty;
        public string EventName = string.Empty;
        public string MicroId = string.Empty;
        public int MicroIndex;
        public string Action = string.Empty;
        public string FeedbackText = string.Empty;
        public string SfxFeedback = string.Empty;
        public string CameraFeedback = string.Empty;
        public float SimTimeSec;
        public int WalletDelta;
        public int StatusDelta;
        public int TimeDeltaSec;
    }

    public sealed class ContextRuleCore
    {
        public string[] Seasons = new string[0];
        public string[] Times = new string[0];
        public string[] Conditions = new string[0];

        public bool Matches(string season, string time, string condition)
        {
            return EmptyOrIn(Seasons, season) && EmptyOrIn(Times, time) && EmptyOrIn(Conditions, condition);
        }

        private static bool EmptyOrIn(string[] list, string value)
        {
            if (list == null || list.Length == 0) return true;
            if (string.IsNullOrEmpty(value)) return true;
            for (int i = 0; i < list.Length; i++) if (list[i] == value) return true;
            return false;
        }
    }

    /// <summary>结算时传给纯规则层的即时快照（钱包/心态/电量/时钟由 CityInteractionDirector 与 RiderController 持有）。</summary>
    public sealed class SessionSnapshot
    {
        public float RouteS;
        public float Lateral = 5.05f;
        public float SpeedKmh;
        public float ForwardDotTangent = 1f;
        public int Wallet = 50;
        public int Mood = 74;
        public float Battery = 100f;
        public float ClockSec = 18f * 3600f + 20f * 60f;
        public IList<string> Chronicle = new List<string>();
        public bool ModalBlockedExternal;
        public bool AutoEventsEnabled = true;
    }

    /// <summary>一次后果结算的纯输出（由外壳一次性应用到 CityInteractionDirector / RiderController）。</summary>
    public sealed class MainlineOutcomeResult
    {
        public string EventId = string.Empty;
        public string EventName = string.Empty;
        public string ChoiceId = string.Empty;
        public string ChoiceLabel = string.Empty;
        public string Kind = "info";
        public string Visual = string.Empty;
        public string Text = string.Empty;
        public int WalletDelta;
        public int StatusDelta;
        public int TimeDeltaSec;
        public float StunSeconds;
        public bool HasBatteryChange;
        public float BatteryAfter = 100f;
        public int FineDelta;
        public int CrashDelta;
        public string ChronicleUnlock = string.Empty;
        public string WeatherAfter = string.Empty;
        public bool IsTimeout;
        public bool IsAuto;
    }
}
