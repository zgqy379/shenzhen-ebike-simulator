using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>P6 开发期审计：查看 glTFast 对 10 个角色 GLB 的导入产物（prefab 结构/骨骼/动画片段/材质/面数）。</summary>
public static class CharacterImportAudit
{
    private const string Root = "Assets/Models/Characters";
    private const string OutPath = "Logs/character-import-audit.txt";

    [MenuItem("Build/P6 角色导入审计")]
    public static void Run()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        StringBuilder sb = new StringBuilder();
        List<string> glbs = new List<string>();
        foreach (string f in Directory.GetFiles(Path.Combine(Application.dataPath, "Models/Characters"), "*.glb", SearchOption.AllDirectories))
        {
            glbs.Add("Assets" + f.Substring(Application.dataPath.Length).Replace('\\', '/'));
        }
        glbs.Sort(StringComparer.Ordinal);
        sb.AppendLine("models=" + glbs.Count);
        foreach (string path in glbs)
        {
            GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(path);
            sb.AppendLine("=== " + path + " main=" + (root != null ? root.GetType().Name + ":" + root.name : "null") + " subassets=" + all.Length);
            if (root != null)
            {
                int smr = 0, mr = 0, anim = 0, boneCount = 0;
                SkinnedMeshRenderer firstSmr = null;
                Transform firstRoot = null;
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (firstRoot == null) { firstRoot = t; sb.AppendLine("  rootScale=" + t.localScale.ToString("F4") + " pos=" + t.localPosition.ToString("F3")); } if (path.EndsWith("OfficeLady.glb") && t != root.transform && !t.name.StartsWith("mixamorig_") && sb.Length < 200000) sb.AppendLine("    node " + t.name + " parent=" + (t.parent != null ? t.parent.name : "null") + " pos=" + t.localPosition.ToString("F3") + " rot=" + t.localEulerAngles.ToString("F1") + " scale=" + t.localScale.ToString("F2"));
                    if (t.name.StartsWith("mixamorig_", StringComparison.Ordinal)) boneCount++;
                }
                foreach (SkinnedMeshRenderer s in root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) { smr++; if (firstSmr == null) firstSmr = s; }
                foreach (MeshRenderer m in root.GetComponentsInChildren<MeshRenderer>(true)) mr++;
                foreach (Animation a in root.GetComponentsInChildren<Animation>(true)) { anim++; sb.AppendLine("  legacy Animation on " + a.gameObject.name + " clips=" + a.GetClipCount()); }
                foreach (Animator a in root.GetComponentsInChildren<Animator>(true)) sb.AppendLine("  Animator on " + a.gameObject.name + " controller=" + (a.runtimeAnimatorController != null ? a.runtimeAnimatorController.name : "null"));
                sb.AppendLine("  children=" + root.transform.childCount + " transforms=" + root.GetComponentsInChildren<Transform>(true).Length + " smr=" + smr + " mr=" + mr + " mixamorig=" + boneCount);
                if (firstSmr != null)
                {
                    Mesh mesh = firstSmr.sharedMesh;
                    sb.AppendLine("  smrGo=" + firstSmr.gameObject.name + " mesh=" + (mesh != null ? mesh.name + " tris=" + (mesh.triangles.Length / 3) + " verts=" + mesh.vertexCount + " blendshapes=" + mesh.blendShapeCount + " bones=" + firstSmr.bones.Length + " bounds=" + firstSmr.bounds.size.ToString("F3") : "null"));
                    sb.AppendLine("  rootBone=" + (firstSmr.rootBone != null ? firstSmr.rootBone.name : "null") + " mats=" + firstSmr.sharedMaterials.Length);
                    foreach (Transform b in firstSmr.bones) { if (b != null) sb.AppendLine("    bone " + b.name + " parent=" + (b.parent != null ? b.parent.name : "null") + " pos=" + b.localPosition.ToString("F3")); }
                }
            }
            foreach (UnityEngine.Object o in all)
            {
                if (o is AnimationClip clip)
                {
                    var binds = AnimationUtility.GetCurveBindings(clip); var paths = new HashSet<string>(); foreach (var b in binds) paths.Add(b.path); sb.AppendLine("  clip " + clip.name + " len=" + clip.length.ToString("F3") + " legacy=" + clip.legacy + " humanMotion=" + clip.humanMotion + " curves=" + binds.Length + " paths=" + paths.Count + " sample=" + string.Join("|", new List<string>(paths).GetRange(0, Math.Min(4, paths.Count))));
                }
                else if (o is Mesh m && o != null && !(o is SkinnedMeshRenderer))
                {
                    sb.AppendLine("  meshAsset " + m.name + " tris=" + (m.triangles.Length / 3) + " verts=" + m.vertexCount);
                }
                else if (o is Material mat)
                {
                    sb.AppendLine("  material " + mat.name + " shader=" + mat.shader.name + " tex=" + (mat.mainTexture != null ? mat.mainTexture.name + "(" + mat.mainTexture.width + "x" + mat.mainTexture.height + ")" : "null"));
                }
                else if (o is Texture2D t)
                {
                    sb.AppendLine("  texture " + t.name + " " + t.width + "x" + t.height);
                }
            }
        }
        string full = Path.Combine(Path.GetDirectoryName(Application.dataPath), OutPath);
        File.WriteAllText(full, sb.ToString(), new UTF8Encoding(false));
        Debug.Log("[CharacterAudit] wrote " + full + "\n" + sb.ToString());
    }
}