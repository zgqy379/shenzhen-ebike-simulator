using System.Globalization;
using UnityEngine;

/// <summary>
/// M0 最小 HUD（需求 13.2：HUD 只做速度与电量；这里额外把倾角与电机主频也放出来，便于现场标定）。
///
/// 故意用 OnGUI 而不是 uGUI / UI Toolkit：
///   1. 工程 UI 框架还没定型（技术架构设计里"UI 框架"仍是未决项），现在建 Canvas 会先污染结构；
///   2. OnGUI 不需要字体与图集资产，也不改任何美术资源，M0 阶段只是给人看的临时仪表；
///   3. 正式 HUD 在 UI 框架定了之后重做，这个脚本到时整份删掉即可（独立文件，不牵连别的脚本）。
/// </summary>
public class M0Hud : MonoBehaviour
{
    [Header("引用")]
    public RiderController rider;
    public MotorSound motor;
    public M0TrafficPool traffic;

    [Header("显示")]
    public bool visible = true;

    [Tooltip("HUD 显示开关按键提示，实际按键在 M0Input 里统一处理（F1）。")]
    public string toggleHint = "F1";

    private GUIStyle _title;
    private GUIStyle _line;
    private Texture2D _panel;

    private float _fpsAccum;
    private int _fpsFrames;
    private float _fps;
    private float _fpsLogTimer;

    private void Awake()
    {
        _panel = new Texture2D(1, 1);
        _panel.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.55f));
        _panel.Apply();
    }

    private void Update()
    {
        if (M0Input.HudTogglePressed) visible = !visible;
        if (M0Input.MuteTogglePressed) M0Sfx.ToggleMute();

        // 帧率基线：模拟器上 Android 侧取不到 Unity 的帧统计（Unity 用自己的 SurfaceView 直出，
        // dumpsys gfxinfo / SurfaceFlinger --latency 都没有帧时间戳），所以在引擎侧实测并显示。
        _fpsAccum += Time.unscaledDeltaTime;
        _fpsFrames++;
        if (_fpsFrames >= 30)
        {
            _fps = _fpsFrames / Mathf.Max(_fpsAccum, 0.0001f);
            _fpsAccum = 0f;
            _fpsFrames = 0;
        }

        // 每 3 秒打一条日志，留一份文本证据（截图之外的第二重核对）。
        _fpsLogTimer += Time.unscaledDeltaTime;
        if (_fpsLogTimer >= 3f)
        {
            _fpsLogTimer = 0f;
            Debug.Log(string.Format("[M0-FPS] {0:F1} fps", _fps));
        }
    }

    private void OnGUI()
    {
        if (!visible || rider == null) return;
        // P9：城市模式改由 CityHud 绘制正式「收工 · 路牌与仪表」HUD；旧调试 HUD 只保留给 M0 遗留场景与历史探针。
        if (CityModeDirector.Instance != null && CityModeDirector.Instance.Active) return;

        if (_title == null)
        {
            _title = new GUIStyle(GUI.skin.label);
            _title.font = RuntimeFont.Get();
            _title.fontSize = Mathf.RoundToInt(16f * (Screen.height / 720f));
            _title.fontStyle = FontStyle.Bold;
            _title.normal.textColor = new Color(0.95f, 0.95f, 0.92f);

            _line = new GUIStyle(GUI.skin.label);
            _line.font = RuntimeFont.Get();
            _line.fontSize = Mathf.RoundToInt(14f * (Screen.height / 720f));
            _line.normal.textColor = new Color(0.86f, 0.90f, 0.92f);
        }

        float s = Screen.height / 720f;
        float x = 18f * s;
        float y = 16f * s;
        float w = 272f * s;
        ClimateDirector climate = ClimateDirector.Instance;
        bool climateOn = climate != null && climate.Applied;
        SectionDirector sections = SectionDirector.Instance;
        bool sectionOn = sections != null && sections.Active && sections.Current != null;
        GraphicsQualityDirector quality = GraphicsQualityDirector.Instance;
        bool qualityOn = quality != null && quality.Applied;
        bool noticeOn = qualityOn && quality.NoticeActive;
        CityModeDirector city = CityModeDirector.Instance;
        bool cityOn = city != null && city.Active;
        w = (cityOn ? 320f : 272f) * s;
        float h = ((climateOn ? 196f : 170f) + (cityOn ? 40f : 0f) + (sectionOn ? 20f : 0f) + (qualityOn ? 20f : 0f) + (noticeOn ? 20f : 0f)) * s;

        GUI.DrawTexture(new Rect(x - 8f * s, y - 8f * s, w, h), _panel);

        GUI.Label(new Rect(x, y, w, 22f * s), cityOn ? "深圳电鸡模拟器 · 城市模式" : "深圳电鸡模拟器 · M0 技术 Demo", _title);
        y += 26f * s;

        if (cityOn)
        {
            GUI.Label(new Rect(x, y, w, 20f * s), city.HudProgressLine(), _line);
            y += 20f * s;
            GUI.Label(new Rect(x, y, w, 20f * s), city.HudRouteLine(), _line);
            y += 20f * s;
        }

        if (climateOn)
        {
            GUI.Label(new Rect(x, y, w, 20f * s), "气候  " + climate.Label, _line);
            y += 20f * s;
        }

        if (qualityOn)
        {
            GUI.Label(new Rect(x, y, w, 20f * s), quality.HudLine(), _line);
            y += 20f * s;
        }

        if (sectionOn)
        {
            GUI.Label(new Rect(x, y, w, 20f * s), "路段  " + SectionLine(sections), _line);
            y += 20f * s;
        }

        float speed = rider.SpeedKmh;
        GUI.Label(new Rect(x, y, w, 20f * s), string.Format("速度  {0,5:F1} / {1:F0} km/h", speed, rider.EffectiveMaxSpeedKmh), _line);
        y += 20f * s;

        GUI.Label(new Rect(x, y, w, 20f * s), string.Format("倾角  {0,5:F1}°  (上限 {1:F0}°)", rider.LeanAngleDeg, rider.maxLeanDeg), _line);
        y += 20f * s;

        GUI.Label(new Rect(x, y, w, 20f * s), string.Format("电量  {0,5:F1}%   里程 {1:F0} m", rider.BatteryPercent, rider.DistanceMeters), _line);
        y += 20f * s;

        float whine = motor != null ? motor.CurrentWhineHz : MotorSound.KWhine * speed;
        GUI.Label(new Rect(x, y, w, 20f * s), string.Format("电机主频  {0,6:F0} Hz", whine), _line);
        y += 20f * s;

        string poolText = traffic != null
            ? string.Format("AI  {0} / 池 {1}", traffic.ActiveCount, traffic.Capacity)
            : "AI  -";
        GUI.Label(new Rect(x, y, w, 20f * s), poolText, _line);
        y += 20f * s;

        GUI.Label(new Rect(x, y, w, 20f * s), string.Format("帧率  {0,5:F1} FPS", _fps), _line);
        y += 20f * s;

        if (noticeOn)
        {
            GUI.Label(new Rect(x, y, w + 180f * s, 20f * s), quality.LastNotice, _line);
        }

        // 触屏控件出现后（真机）不再绘制键盘提示，避免与左半屏转向热区重叠。
        if (!M0TouchState.ControlsVisible)
        {
            string hint = "W 加速   S / 空格 刹车   A D 转向   H 喇叭   鼠标右键 环视   F1 隐藏   " + (M0Sfx.Muted ? "M 开声" : "M 静音");
            GUI.Label(new Rect(18f * s, Screen.height - 30f * s, Screen.width - 36f * s, 22f * s), hint, _line);
        }
    }

    private static string SectionLine(SectionDirector sections)
    {
        SectionDef sec = sections.Current;
        string tail = sec.Push
            ? "推行 ≤" + sec.LimitKmh.ToString("0", CultureInfo.InvariantCulture)
            : "限速 " + sec.LimitKmh.ToString("0", CultureInfo.InvariantCulture);
        return sec.Id + " " + sec.Name + " · " + tail;
    }
}
