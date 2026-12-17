using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 画质（Look-Dev）配置。由 Editor/M0LookDevSetup 生成到 Resources/LookDev/LookDevProfile.asset，
/// 运行时由 CinematicLook 读取并应用；参数集中在这里，改观感不用动场景 YAML 或代码。
/// 目标：对应 美术方向基准 v0.5 的「写实、电影感、青橙调色、深圳湿热黄昏、湿地面」。
/// </summary>
public sealed class LookDevProfile : ScriptableObject
{
    [Header("天空与环境")]
    public Material skyboxMaterial;
    public float ambientIntensity = 1f;
    public float reflectionIntensity = 1f;
    public Color fogColor = new Color(0.30f, 0.24f, 0.27f, 1f);
    public float fogDensity = 0.0125f;

    [Header("主光 / 补光（覆盖场景里的 M0_Sun_Dusk / M0_Fill_Cool）")]
    public Vector3 sunEuler = new Vector3(10f, -36f, 0f);
    public Color sunColor = new Color(1.00f, 0.68f, 0.44f, 1f);
    public float sunIntensity = 1.55f;
    public Color fillColor = new Color(0.55f, 0.68f, 0.95f, 1f);
    public float fillIntensity = 0.32f;

    [Header("后期（URP Volume）")]
    public VolumeProfile volumeProfile;

    [Header("材质升级（程序化 M0_* → CC0 扫描材质）")]
    public Material roadMaterial;
    public Material sidewalkMaterial;
    public Material buildingAMaterial;
    public Material buildingBMaterial;
    public Material buildingCMaterial;

    [Header("建筑窗灯（自发光贴图）")]
    public Texture2D windowEmissionMap;
    public Color windowEmissionColor = new Color(2.2f, 1.75f, 1.3f, 1f);

    [Header("尾灯")]
    public Material tailLightMaterial;
}
