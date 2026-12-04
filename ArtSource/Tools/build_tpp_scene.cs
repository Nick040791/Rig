using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using System.Linq;

var characterFbx = "Assets/Characters/Nicholas/Nicholas_rigged_fingers.fbx";
var weaponFbx = "Assets/Weapons/M4A1/Meshy_AI_low_poly_m4a1_rifle_20261202_texture.fbx";

// world: up +Y, character forward +Z, character right +X
var rightWristTarget = new Vector3(0.05f, 1.26f, 0.16f);
var leftWristTarget = new Vector3(-0.01f, 1.25f, 0.40f);
const float PalmOffset = 0.045f;    // wrist -> palm centre along the finger direction
var gripLocal = new Vector3(-0.14f, -0.06f, 0f);   // pistol grip in rifle space

var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
var sun = new GameObject("Directional Light").AddComponent<Light>();
sun.type = LightType.Directional; sun.intensity = 1.5f; sun.color = new Color(1f, 0.96f, 0.9f);
sun.transform.rotation = Quaternion.Euler(48f, 35f, 0f);
sun.shadows = LightShadows.Soft;
var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
ground.name = "Ground"; ground.transform.localScale = new Vector3(4f, 1f, 4f);
ground.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.27f, 0.28f, 0.29f) };

var ch = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(characterFbx));
ch.name = "Player"; ch.transform.position = Vector3.zero;
Transform B(string n) => ch.GetComponentsInChildren<Transform>().First(t => t.name == n);

// ---------- torso ----------
var chest = B("Chest");
chest.rotation = Quaternion.AngleAxis(45f, Vector3.up) * chest.rotation;   // blade toward the target

// ---------- IK ----------
void Aim(Transform bone, Transform child, Vector3 target)
{
    Vector3 cur = child.position - bone.position;
    Vector3 want = target - bone.position;
    if (cur.sqrMagnitude < 1e-8f || want.sqrMagnitude < 1e-8f) return;
    bone.rotation = Quaternion.FromToRotation(cur.normalized, want.normalized) * bone.rotation;
}
void TwoBoneIK(Transform upper, Transform lower, Transform end, Vector3 target, Vector3 pole)
{
    Vector3 root = upper.position;
    float a = (lower.position - root).magnitude, b = (end.position - lower.position).magnitude;
    Vector3 toT = target - root;
    float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(a - b) + 0.01f, a + b - 0.005f);
    Vector3 dir = toT.normalized;
    float angA = Mathf.Acos(Mathf.Clamp((a * a + d * d - b * b) / (2f * a * d), -1f, 1f));
    Vector3 p = pole - dir * Vector3.Dot(pole, dir);
    if (p.sqrMagnitude < 1e-6f) p = Vector3.Cross(dir, Vector3.right);
    p.Normalize();
    Vector3 elbow = root + (dir * Mathf.Cos(angA) + p * Mathf.Sin(angA)) * a;
    Aim(upper, lower, elbow);
    Aim(lower, end, root + dir * d);
}

var rUpper = B("RightUpperArm"); var rLower = B("RightLowerArm"); var rHand = B("RightHand");
var lUpper = B("LeftUpperArm");  var lLower = B("LeftLowerArm");  var lHand = B("LeftHand");
TwoBoneIK(rUpper, rLower, rHand, rightWristTarget, new Vector3(0.7f, -1f, -0.3f));
TwoBoneIK(lUpper, lLower, lHand, leftWristTarget, new Vector3(-0.9f, -0.8f, -0.1f));

// ---------- hand orientation ----------
Vector3 HandFingers(Transform h) => (h.GetComponentInChildren<Transform>().GetComponentsInChildren<Transform>()
        .First(t => t.name.Contains("Middle3")).position
      - h.GetComponentsInChildren<Transform>().First(t => t.name.Contains("Middle1")).position).normalized;
Vector3 HandPalm(Transform h)
{
    var ts = h.GetComponentsInChildren<Transform>();
    var i1 = ts.First(t => t.name.Contains("Index1")).position;
    var i3 = ts.First(t => t.name.Contains("Index3")).position;
    var p1 = ts.First(t => t.name.Contains("Pinky1")).position;
    return Vector3.Cross((i3 - i1).normalized, (i1 - p1).normalized).normalized;
}
void OrientHand(Transform h, Vector3 fingers, Vector3 palm)
{
    fingers.Normalize(); palm.Normalize();
    var cur = HandFingers(h);
    h.rotation = Quaternion.FromToRotation(cur, fingers) * h.rotation;
    var p0 = HandPalm(h);
    var projA = Vector3.ProjectOnPlane(p0, fingers);
    var projB = Vector3.ProjectOnPlane(palm, fingers);
    if (projA.sqrMagnitude > 1e-8f && projB.sqrMagnitude > 1e-8f)
        h.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(projA, projB, fingers), fingers) * h.rotation;
}
void CurlHand(Transform h, Vector3 palmNormal, float angle)
{
    var ts = h.GetComponentsInChildren<Transform>();
    foreach (var t in ts)
    {
        if (!(t != h && (t.name.Contains("Index") || t.name.Contains("Middle") || t.name.Contains("Ring") ||
                         t.name.Contains("Pinky") || t.name.Contains("Thumb")))) continue;
        var fingers = (t.childCount > 0) ? (t.GetChild(0).position - t.position).normalized : HandFingers(h);
        var axis = Vector3.Cross(palmNormal, fingers);
        if (axis.sqrMagnitude < 1e-6f) continue;
        float ang = t.name.Contains("Thumb") ? angle * 0.5f : angle;
        if (t.name.EndsWith("2")) ang *= 0.85f;
        if (t.name.EndsWith("3")) ang *= 0.7f;
        t.rotation = Quaternion.AngleAxis(ang, axis.normalized) * t.rotation;
    }
}

// ---------- weapon derived from the hands ----------
var barrel = (lHand.position - rHand.position).normalized;             // points where the support hand is
var wUp = Vector3.ProjectOnPlane(Vector3.up, barrel).normalized;
var wRight = Vector3.Cross(barrel, wUp).normalized;

OrientHand(rHand, -wRight, barrel);    // right palm faces the barrel, fingers wrap across
OrientHand(lHand, wRight, wUp);        // support palm under the handguard, fingers wrap across

var weapon = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(weaponFbx));
weapon.name = "M4A1";
var gripWorld = rHand.position + (-wRight) * PalmOffset;               // palm centre
weapon.transform.rotation = Quaternion.LookRotation(wRight, wUp);
weapon.transform.position = gripWorld - (barrel * gripLocal.x + wUp * gripLocal.y);
weapon.transform.SetParent(rHand, true);

CurlHand(rHand, barrel, 38f);
CurlHand(lHand, wUp, 34f);

// ---------- camera ----------
var camGo = new GameObject("Main Camera");
var cam = camGo.AddComponent<Camera>();
cam.fieldOfView = 45f; cam.nearClipPlane = 0.05f; cam.tag = "MainCamera";
camGo.AddComponent<AudioListener>();
camGo.transform.position = new Vector3(0.82f, 1.50f, -1.10f);
camGo.transform.LookAt(new Vector3(0.34f, 1.38f, 0.22f));
var osc = camGo.AddComponent<OverShoulderCamera>();
osc.target = ch.transform; osc.distance = 1.32f; osc.height = 1.41f; osc.shoulder = 0.30f; osc.fov = 45f;

EditorSceneManager.SaveScene(scene, "Assets/Scenes/TPP_OverShoulder.unity");

var rShoulder = rUpper.position;
"wristR=" + rHand.position.ToString("F3") + " dR=" + (rHand.position - rightWristTarget).magnitude.ToString("F3") +
"\nwristL=" + lHand.position.ToString("F3") + " dL=" + (lHand.position - leftWristTarget).magnitude.ToString("F3") +
"\nstock=" + (weapon.transform.position + barrel * -0.478f + wUp * 0.02f).ToString("F3") + " shoulderR=" + rShoulder.ToString("F3") +
"\nbarrel=" + barrel.ToString("F2") + " grip=" + gripWorld.ToString("F3")
