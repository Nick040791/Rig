using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.Collections.Generic;
using System.Linq;
using System.Text;

public static class ClipStride
{
    const string Root = "Assets/Kevin Iglesias/Human Animations/Animations/Male/";
    public static string Run()
    {
        var temp = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(temp);
        var sb = new StringBuilder();
        try
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/NicholasTacticalPlayer.prefab");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var animator = go.GetComponentInChildren<Animator>(true);
            foreach (var c in new[] { "Movement/Walk/HumanM@Walk01_Forward.fbx", "Movement/Run/HumanM@Run01_Forward.fbx", "Movement/Walk/HumanM@Walk01_Left.fbx", "Movement/Walk/HumanM@Walk01_Right.fbx" })
            {
                var clip = AssetDatabase.LoadAllAssetsAtPath(Root + c).OfType<AnimationClip>().FirstOrDefault(x => !x.name.StartsWith("__preview__"));
                if (clip == null) { sb.AppendLine("missing " + c); continue; }
                var samples = Sample(go, animator, clip);
                sb.AppendLine(c + " length=" + clip.length.ToString("F2") + " naturalSpeed=" + NaturalSpeed(samples).ToString("F2"));
            }
            return sb.ToString();
        }
        finally { EditorSceneManager.CloseScene(temp, true); }
    }

    static List<(float t, Vector3 l, Vector3 r)> Sample(GameObject go, Animator animator, AnimationClip clip)
    {
        var left = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        var right = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        var list = new List<(float, Vector3, Vector3)>();
        int n = Mathf.Max(8, Mathf.RoundToInt(clip.length * 60f));
        for (int i = 0; i <= n; i++)
        {
            float t = clip.length * i / n;
            clip.SampleAnimation(animator.gameObject, t);
            list.Add((t, go.transform.InverseTransformPoint(left.position), go.transform.InverseTransformPoint(right.position)));
        }
        return list;
    }

    static float NaturalSpeed(List<(float t, Vector3 l, Vector3 r)> s)
    {
        var speeds = new List<float>();
        bool prevLower = s[0].l.y < s[0].r.y;
        for (int i = 1; i < s.Count; i++)
        {
            float dt = s[i].t - s[i - 1].t;
            if (dt <= 0.0001f) continue;
            bool lower = s[i].l.y < s[i].r.y;
            if (lower == prevLower)
            {
                Vector3 d = lower ? s[i].l - s[i - 1].l : s[i].r - s[i - 1].r;
                d.y = 0f;
                float speed = d.magnitude / dt;
                if (speed > 0.05f) speeds.Add(speed);
            }
            prevLower = lower;
        }
        if (speeds.Count == 0) return 0f;
        speeds.Sort();
        return speeds[Mathf.Clamp((int)(speeds.Count * 0.35f), 0, speeds.Count - 1)];
    }
}
