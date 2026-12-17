using UnityEngine;

/// <summary>
/// 湿路面后期收尾（2026-12-17 运行时验收发现：夜间路灯/天空盒反射在 CC0_Asphalt 的
/// 高频法线 + 0.92 光滑度下出现大面积白色星点噪点，像撒了盐）。
/// CinematicLook 按材质名把 M0_RoadWet 映射成 CC0_Asphalt 之后，本组件在 Start 阶段
/// 取一份路面材质实例，压低法线强度与光滑度，保留沥青纹理和湿反光但消掉闪烁噪点。
/// 只改运行时实例，不改 CC0 资产文件；CinematicLook 合并后可并入 LookDev 调参。
/// </summary>
[DefaultExecutionOrder(10000)]
public class M0RoadPolish : MonoBehaviour
{
    public float roadSmoothness = 0.84f;
    public float roadBumpScale = 0.36f;
    public float roadMetallic = 0.04f;

    private void Start()
    {
        Apply();
    }

    public void Apply()
    {
        GameObject roadGo = GameObject.Find("M0_Road_Surface");
        if (roadGo == null) return;
        Renderer r = roadGo.GetComponent<Renderer>();
        if (r == null) return;
        Material m = r.material; // 运行时实例，避免改到共享资产
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", roadSmoothness);
        if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", roadBumpScale);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", roadMetallic);
        Debug.Log(string.Format("[M0RoadPolish] 路面材质 {0}：Smoothness={1:F2} BumpScale={2:F2} Metallic={3:F2}",
            m.name, roadSmoothness, roadBumpScale, roadMetallic));
    }
}