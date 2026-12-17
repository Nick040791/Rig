using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// Cleanly wires Optimal 3D Studio's 88-bone + 52-ARKit Nicholas_Tactical_Production.fbx
/// into Assets/Resources/NicholasTacticalPlayer.prefab AND regenerates Assets/Resources/Nicholas_Arms.asset
/// so both Third-Person and First-Person Arms use the exact 88-bone bindposes and weights.
public static class SwapNicholasProductionRig
{
    const string ProdFbxPath = "Assets/Characters/NicholasTactical/Nicholas_Tactical_Production.fbx";
    const string MatPath = "Assets/Characters/NicholasTactical/Nicholas_Tactical.mat";
    const string PrefabPath = "Assets/Resources/NicholasTacticalPlayer.prefab";
    const string ArmsMeshPath = "Assets/Resources/Nicholas_Arms.asset";
    const string ControllerPath = "Assets/Animations/NicholasTactical.controller";

    public static string Run()
    {
        var fbxGo = AssetDatabase.LoadAssetAtPath<GameObject>(ProdFbxPath);
        if (fbxGo == null) return "ERROR: Missing " + ProdFbxPath;

        var avatar = AssetDatabase.LoadAllAssetsAtPath(ProdFbxPath).OfType<Avatar>().FirstOrDefault();
        if (avatar == null || !avatar.isValid || !avatar.isHuman)
            return "ERROR: Invalid Humanoid Avatar on " + ProdFbxPath;

        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        var ctrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);

        // 1. Rebuild Nicholas_Arms.asset for the new 88-bone bindposes & boneWeights
        var fbxSmr = fbxGo.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (fbxSmr == null || fbxSmr.sharedMesh == null)
            return "ERROR: Missing SkinnedMeshRenderer in " + ProdFbxPath;

        int armsTris = RebuildFirstPersonArmsMesh(fbxSmr);

        // 2. Replace `Model` child inside NicholasTacticalPlayer.prefab with our new 88-bone rig
        var pRoot = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (pRoot == null) return "ERROR: Missing " + PrefabPath;

        var oldModel = pRoot.transform.Find("Model");
        Vector3 savedLocalPos = oldModel != null ? oldModel.localPosition : Vector3.zero;
        Quaternion savedLocalRot = oldModel != null ? oldModel.localRotation : Quaternion.identity;
        Vector3 savedLocalScale = oldModel != null ? oldModel.localScale : Vector3.one;

        // Preserve existing FootstepReceiver audio clips before replacing Model
        AudioClip[] savedSteps = null;
        AudioClip savedLand = null;
        if (oldModel != null)
        {
            var oldFr = oldModel.GetComponent<FootstepReceiver>();
            if (oldFr != null)
            {
                savedSteps = oldFr.steps;
                savedLand = oldFr.landClip;
            }
            UnityEngine.Object.DestroyImmediate(oldModel.gameObject);
        }

        var newModel = (GameObject)PrefabUtility.InstantiatePrefab(fbxGo, pRoot.transform);
        newModel.name = "Model";
        newModel.transform.localPosition = savedLocalPos;
        newModel.transform.localRotation = savedLocalRot;
        newModel.transform.localScale = savedLocalScale;

        // Ensure Nicholas_Tactical.mat is assigned to Nicholas_Mesh
        var bodySmr = newModel.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault();
        if (bodySmr != null)
        {
            bodySmr.gameObject.name = "Nicholas_Mesh";
            if (mat != null)
                bodySmr.sharedMaterials = new[] { mat };
            bodySmr.updateWhenOffscreen = true;
        }

        // Configure Animator with fresh 88-bone Humanoid Avatar & NicholasTactical.controller
        var anim = newModel.GetComponent<Animator>() ?? newModel.AddComponent<Animator>();
        anim.avatar = avatar;
        anim.runtimeAnimatorController = ctrl;
        anim.applyRootMotion = false;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        // Attach TacticalCharacterAnimation & FootstepReceiver
        var tacAnim = newModel.GetComponent<TacticalCharacterAnimation>() ?? newModel.AddComponent<TacticalCharacterAnimation>();
        var fr = newModel.GetComponent<FootstepReceiver>() ?? newModel.AddComponent<FootstepReceiver>();
        if (savedSteps != null && savedSteps.Length > 0) fr.steps = savedSteps;
        if (savedLand != null) fr.landClip = savedLand;

        // Verify RightHand/WeaponSocket exists
        var rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
        Transform ws = rh != null ? rh.Find("WeaponSocket") : null;
        if (rh != null && ws == null)
        {
            var go = new GameObject("WeaponSocket");
            ws = go.transform;
            ws.SetParent(rh, false);
        }

        PrefabUtility.SaveAsPrefabAsset(pRoot, PrefabPath);
        int finalBones = bodySmr != null && bodySmr.bones != null ? bodySmr.bones.Length : 0;
        int finalMorphs = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.blendShapeCount : 0;
        PrefabUtility.UnloadPrefabContents(pRoot);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return $"OK prefab={PrefabPath} bones={finalBones} morphs={finalMorphs} armsTris={armsTris} weaponSocket={(ws != null)} avatarValid={avatar.isValid}";
    }

    static int RebuildFirstPersonArmsMesh(SkinnedMeshRenderer srcSmr)
    {
        var src = srcSmr.sharedMesh;
        var bones = srcSmr.bones;
        var armBoneIndices = new HashSet<int>();
        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] == null) continue;
            string n = bones[i].name.ToLowerInvariant();
            if (n.Contains("upperarm") || n.Contains("lowerarm") || n.Contains("hand") ||
                n.Contains("thumb") || n.Contains("index") || n.Contains("middle") ||
                n.Contains("ring") || n.Contains("pinky") || n.Contains("weapon"))
            {
                armBoneIndices.Add(i);
            }
        }

        var weights = src.boneWeights;
        bool[] isArmVert = new bool[src.vertexCount];
        for (int i = 0; i < weights.Length; i++)
        {
            var bw = weights[i];
            float wArm = 0f;
            if (armBoneIndices.Contains(bw.boneIndex0)) wArm += bw.weight0;
            if (armBoneIndices.Contains(bw.boneIndex1)) wArm += bw.weight1;
            if (armBoneIndices.Contains(bw.boneIndex2)) wArm += bw.weight2;
            if (armBoneIndices.Contains(bw.boneIndex3)) wArm += bw.weight3;
            isArmVert[i] = wArm >= 0.45f;
        }

        var oldToNew = new Dictionary<int, int>();
        var newVerts = new List<Vector3>();
        var newNorms = new List<Vector3>();
        var newTans = new List<Vector4>();
        var newUvs = new List<Vector2>();
        var newWeights = new List<BoneWeight>();
        var newTris = new List<int>();

        var verts = src.vertices;
        var norms = src.normals;
        var tans = src.tangents;
        var uvs = src.uv;
        var tris = src.triangles;

        int MapVert(int oi)
        {
            if (oldToNew.TryGetValue(oi, out int ni)) return ni;
            ni = newVerts.Count;
            oldToNew[oi] = ni;
            newVerts.Add(verts[oi]);
            if (norms != null && norms.Length > oi) newNorms.Add(norms[oi]);
            if (tans != null && tans.Length > oi) newTans.Add(tans[oi]);
            if (uvs != null && uvs.Length > oi) newUvs.Add(uvs[oi]);
            newWeights.Add(weights[oi]);
            return ni;
        }

        for (int t = 0; t < tris.Length; t += 3)
        {
            int a = tris[t], b = tris[t + 1], c = tris[t + 2];
            if (isArmVert[a] || isArmVert[b] || isArmVert[c])
            {
                newTris.Add(MapVert(a));
                newTris.Add(MapVert(b));
                newTris.Add(MapVert(c));
            }
        }

        var armsMesh = AssetDatabase.LoadAssetAtPath<Mesh>(ArmsMeshPath);
        if (armsMesh == null)
        {
            armsMesh = new Mesh();
            AssetDatabase.CreateAsset(armsMesh, ArmsMeshPath);
        }
        armsMesh.Clear();
        armsMesh.name = "Nicholas_Arms";
        armsMesh.indexFormat = newVerts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        armsMesh.SetVertices(newVerts);
        if (newNorms.Count == newVerts.Count) armsMesh.SetNormals(newNorms);
        if (newTans.Count == newVerts.Count) armsMesh.SetTangents(newTans);
        if (newUvs.Count == newVerts.Count) armsMesh.SetUVs(0, newUvs);
        armsMesh.boneWeights = newWeights.ToArray();
        armsMesh.bindposes = src.bindposes;
        armsMesh.SetTriangles(newTris, 0);
        armsMesh.RecalculateBounds();
        EditorUtility.SetDirty(armsMesh);
        return newTris.Count / 3;
    }
}
