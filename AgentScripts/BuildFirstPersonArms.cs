using UnityEngine;
using UnityEditor;
using System;
using System.Collections.Generic;
using System.Linq;

public static class BuildFirstPersonArms
{
    const string PrefabPath = "Assets/Resources/NicholasTacticalPlayer.prefab";
    const string MeshPath = "Assets/Resources/Nicholas_Arms.asset";

    public static string Run()
    {
        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (root == null) return "missing player prefab";
        try
        {
            var animator = root.GetComponentInChildren<Animator>(true);
            var body = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == "Nicholas_Mesh");
            if (animator == null || body == null || body.sharedMesh == null) return "missing animator/body mesh";
            var source = body.sharedMesh;
            var bones = body.bones;
            var armBones = new HashSet<int>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "LeftUpperArm" || t.name == "LeftLowerArm" ||
                    t.name == "RightUpperArm" || t.name == "RightLowerArm" ||
                    t.name.StartsWith("LeftHand", StringComparison.Ordinal) ||
                    t.name.StartsWith("RightHand", StringComparison.Ordinal))
                {
                    int index = Array.IndexOf(bones, t);
                    if (index >= 0) armBones.Add(index);
                }
            }
            if (armBones.Count == 0) return "no arm bones matched";

            var weights = source.boneWeights;
            float ArmWeight(BoneWeight w)
            {
                float sum = 0f;
                if (armBones.Contains(w.boneIndex0)) sum += w.weight0;
                if (armBones.Contains(w.boneIndex1)) sum += w.weight1;
                if (armBones.Contains(w.boneIndex2)) sum += w.weight2;
                if (armBones.Contains(w.boneIndex3)) sum += w.weight3;
                return sum;
            }
            var armWeights = weights.Select(ArmWeight).ToArray();
            var triangles = source.triangles;
            var keep = new List<int>(triangles.Length / 2);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                if (armWeights[a] >= 0.55f && armWeights[b] >= 0.55f && armWeights[c] >= 0.55f)
                {
                    keep.Add(a); keep.Add(b); keep.Add(c);
                }
            }
            if (keep.Count == 0) return "no arm triangles selected";

            var used = keep.Distinct().OrderBy(i => i).ToArray();
            var remap = new int[source.vertexCount];
            for (int i = 0; i < used.Length; i++) remap[used[i]] = i;
            var trianglesOut = keep.Select(i => remap[i]).ToArray();
            var vertices = source.vertices;
            var normals = source.normals;
            var tangents = source.tangents;
            var uv = source.uv;
            var boneWeights = source.boneWeights;
            var mesh = new Mesh { name = "Nicholas_Arms", indexFormat = source.indexFormat };
            mesh.vertices = used.Select(i => vertices[i]).ToArray();
            if (normals != null && normals.Length == source.vertexCount) mesh.normals = used.Select(i => normals[i]).ToArray();
            if (tangents != null && tangents.Length == source.vertexCount) mesh.tangents = used.Select(i => tangents[i]).ToArray();
            if (uv != null && uv.Length == source.vertexCount) mesh.uv = used.Select(i => uv[i]).ToArray();
            mesh.boneWeights = used.Select(i => boneWeights[i]).ToArray();
            mesh.bindposes = source.bindposes;
            mesh.SetTriangles(trianglesOut, 0);
            mesh.RecalculateBounds();

            var old = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if (old != null) AssetDatabase.DeleteAsset(MeshPath);
            AssetDatabase.CreateAsset(mesh, MeshPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return $"armBones={armBones.Count} sourceTris={triangles.Length / 3} armTris={keep.Count / 3} sourceVerts={source.vertexCount} armVerts={used.Length} mesh={MeshPath}";
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
