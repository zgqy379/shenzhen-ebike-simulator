using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// GpuInstancingPolicy 的运行期兜底执行器：仅当策略关闭 GPU Instancing 时工作。
/// 项目内部分 .mat 资产自身带有 m_EnableInstancingVariants=1，且场景/行人在运行时异步生成，
/// 因此在启动与各场景加载后的若干延迟时间点清扫已加载材质，保证 OpenGL 系后端不会漏出
/// INSTANCING_ON 变体。非 GL 后端（策略 Enabled=true）完全空转退出，不影响 Windows。
/// </summary>
public sealed class GpuInstancingPolicyRuntime : MonoBehaviour
{
    private static GpuInstancingPolicyRuntime _instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (GpuInstancingPolicy.Enabled) return;
        if (_instance != null) return;
        GameObject go = new GameObject("GpuInstancingPolicyRuntime");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<GpuInstancingPolicyRuntime>();
        _instance.Sweep("bootstrap");
    }

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        Sweep("sceneLoaded:" + scene.name);
        StartCoroutine(DeferredSweeps(scene.name));
    }

    private IEnumerator DeferredSweeps(string label)
    {
        float[] delays = { 1f, 3f, 8f, 15f, 30f };
        float prev = 0f;
        for (int i = 0; i < delays.Length; i++)
        {
            yield return new WaitForSecondsRealtime(Mathf.Max(0.1f, delays[i] - prev));
            prev = delays[i];
            Sweep("deferred:" + label + ":+" + delays[i].ToString(System.Globalization.CultureInfo.InvariantCulture) + "s");
        }
    }

    private void Sweep(string reason)
    {
        if (GpuInstancingPolicy.Enabled) return;
        int changed = GpuInstancingPolicy.ForceDisableLoadedMaterials();
        Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "{0} active mode=SRP_BATCHER_ONLY reason={1} changedMaterials={2} api={3} srpBatcher={4} instancingArraySizeAvoided",
            GpuInstancingPolicy.LogTag, reason, changed, SystemInfo.graphicsDeviceType,
            GraphicsSettings.useScriptableRenderPipelineBatching));
    }
}
