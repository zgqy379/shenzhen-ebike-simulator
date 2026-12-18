using UnityEngine;

namespace SZDQ.Characters
{
    /// <summary>
    /// P6 角色资产库（生成于 Assets/Resources/Characters/CharactersLibrary.asset）：
    ///   - 骑手：Antony（CC BY 4.0，Mixamo 68 关节，29,722 tris ≤ 30k 高档预算）；
    ///   - 行人：9 个 Gobkit CC0 骨骼角色（13 关节，各带 7–28 个 Legacy 动画片段，Walk 1.033 s / Idle 2.033 s）。
    /// 这里同时存下每个角色归一化所需的原始包围盒（glTFast 导入后的 prefab 单位不统一：
    /// People 原始高约 0.15 m、Antony 骨架约 1.8 m），运行时按 1.68 m（行人）/ 1.78 m（骑手）缩放并脚底对齐 y=0。
    /// </summary>
    public sealed class CharactersLibrary : ScriptableObject
    {
        [Header("Rider (Antony, 68 joints)")]
        public GameObject riderPrefab;
        public float riderHeight;
        public Vector3 riderCenter;
        public float riderMinY;
        public int riderTris;
        public int riderJoints;

        [Header("Pedestrians (Gobkit CC0, 9)")]
        public string[] pedestrianNames;
        public GameObject[] pedestrianPrefabs;
        public float[] pedestrianHeight;
        public Vector3[] pedestrianCenter;
        public float[] pedestrianMinY;
        public int[] pedestrianTris;

        [Header("Licence ledger")]
        public string licenseStatus;

        public const float PedestrianTargetHeight = 1.68f;
        public const float RiderTargetHeight = 1.78f;

        public int PedestrianCount { get { return pedestrianPrefabs != null ? pedestrianPrefabs.Length : 0; } }
    }
}