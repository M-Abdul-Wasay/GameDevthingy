#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Bakes keyframed poses into AnimationClips for the Meshy rigs.
//
// Why: the Meshy "all animations" FBX files in this project only contain real motion for the Running take;
// every other take (attacks, idles, deaths, archery) was exported as a frozen pose. These clips replace them.
//
// A pose sets, per body part (generic names, mapped to each rig's bone names):
//   Aim(part, dir)    - point the bone at a direction in body space (x = right, y = up, z = forward)
//   Rot(part, euler)  - rotate the bone relative to its parent (degrees, body space)
//   HipsOffset        - move the hips (metres for a 1.75 m tall character, scaled to the model)
// Bones not mentioned keep their rest pose relative to their parent.
public static class PoseBaker
{
    public class Pose
    {
        public readonly Dictionary<string, Vector3> aim = new Dictionary<string, Vector3>();
        public readonly Dictionary<string, Vector3> rot = new Dictionary<string, Vector3>();
        public Vector3 hipsOffset;
        public readonly Dictionary<string, (Vector3 target, Vector3 pole)> reach = new Dictionary<string, (Vector3, Vector3)>();
        public readonly Dictionary<string, (Vector3 axis, Vector3 dir)> twist = new Dictionary<string, (Vector3, Vector3)>();
        // two-bone IK: put side "L"/"R" hand (or foot with "LLegIK") at a body-space point (metres, 1.75 m character), elbow towards pole
        public Pose Reach(string side, float x, float y, float z, float px, float py, float pz) { reach[side] = (new Vector3(x, y, z), new Vector3(px, py, pz).normalized); return this; }
        // turn a bone about its own length so that a direction fixed to it in the rest pose (body space) points as close as possible to dir
        public Pose Twist(string part, Vector3 restAxis, Vector3 dir) { twist[part] = (restAxis.normalized, dir.normalized); return this; }
        public Pose Aim(string part, float x, float y, float z) { aim[part] = new Vector3(x, y, z).normalized; return this; }
        public Pose Rot(string part, float x, float y, float z) { rot[part] = new Vector3(x, y, z); return this; }
        public Pose Hips(float x, float y, float z) { hipsOffset = new Vector3(x, y, z); return this; }
        public Pose Clone()
        {
            var p = new Pose { hipsOffset = hipsOffset };
            foreach (var kv in aim) p.aim[kv.Key] = kv.Value;
            foreach (var kv in rot) p.rot[kv.Key] = kv.Value;
            foreach (var kv in reach) p.reach[kv.Key] = kv.Value;
            foreach (var kv in twist) p.twist[kv.Key] = kv.Value;
            return p;
        }
        // copy of this pose with some parts replaced
        public Pose With(System.Action<Pose> edit) { var p = Clone(); edit(p); return p; }
    }

    public enum Ease { Smooth, In, Out, Linear, Snap }

    public class Key
    {
        public float time; public Pose pose; public Ease ease;
        public Key(float t, Pose p, Ease e = Ease.Smooth) { time = t; pose = p; ease = e; }
    }

    // generic part -> possible bone names (first match wins)
    static readonly Dictionary<string, string[]> Parts = new Dictionary<string, string[]>
    {
        { "Hips", new[] { "mixamorig:Hips", "Hips" } },
        { "Spine", new[] { "mixamorig:Spine", "Spine" } },
        { "Chest", new[] { "mixamorig:Spine1", "Chest" } },
        { "UpperChest", new[] { "mixamorig:Spine2", "UpperChest" } },
        { "Neck", new[] { "mixamorig:Neck", "Neck" } },
        { "Head", new[] { "mixamorig:Head", "Head" } },
        { "LShoulder", new[] { "mixamorig:LeftShoulder", "LeftShoulder" } },
        { "LArm", new[] { "mixamorig:LeftArm", "LeftUpperArm" } },
        { "LForeArm", new[] { "mixamorig:LeftForeArm", "LeftLowerArm" } },
        { "LHand", new[] { "mixamorig:LeftHand", "LeftHand" } },
        { "RShoulder", new[] { "mixamorig:RightShoulder", "RightShoulder" } },
        { "RArm", new[] { "mixamorig:RightArm", "RightUpperArm" } },
        { "RForeArm", new[] { "mixamorig:RightForeArm", "RightLowerArm" } },
        { "RHand", new[] { "mixamorig:RightHand", "RightHand" } },
        { "LUpLeg", new[] { "mixamorig:LeftUpLeg", "LeftUpperLeg" } },
        { "LLeg", new[] { "mixamorig:LeftLeg", "LeftLowerLeg" } },
        { "LFoot", new[] { "mixamorig:LeftFoot", "LeftFoot" } },
        { "RUpLeg", new[] { "mixamorig:RightUpLeg", "RightUpperLeg" } },
        { "RLeg", new[] { "mixamorig:RightLeg", "RightLowerLeg" } },
        { "RFoot", new[] { "mixamorig:RightFoot", "RightFoot" } },
    };

    // the child each limb part aims at
    static readonly Dictionary<string, string> AimChild = new Dictionary<string, string>
    {
        { "LArm", "LForeArm" }, { "LForeArm", "LHand" }, { "RArm", "RForeArm" }, { "RForeArm", "RHand" },
        { "LUpLeg", "LLeg" }, { "LLeg", "LFoot" }, { "RUpLeg", "RLeg" }, { "RLeg", "RFoot" },
        { "Spine", "Chest" }, { "Chest", "UpperChest" }, { "Neck", "Head" },
    };

    public class Rig
    {
        public GameObject root;                     // model instance (its transform = body space)
        public SkinnedMeshRenderer smr;
        public readonly List<Transform> bones = new List<Transform>();      // in hierarchy order
        public readonly Dictionary<Transform, Quaternion> bindWorld = new Dictionary<Transform, Quaternion>(); // body space
        public readonly Dictionary<Transform, Vector3> bindPos = new Dictionary<Transform, Vector3>();          // body space
        public readonly Dictionary<string, Transform> part = new Dictionary<string, Transform>();
        public Transform hips;
        public float height;                         // body-space height of the head
        public string Path(Transform t) => AnimationUtility.CalculateTransformPath(t, root.transform);
    }

    public static Rig LoadRig(string modelPath)
    {
        var go = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(modelPath));
        go.hideFlags = HideFlags.HideAndDontSave;
        go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        go.transform.localScale = Vector3.one;
        var rig = new Rig { root = go };
        rig.smr = go.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r => r.bones.Length).First();
        var world = new Dictionary<Transform, Matrix4x4>();
        for (int i = 0; i < rig.smr.bones.Length; i++)
            if (rig.smr.bones[i] != null)
                world[rig.smr.bones[i]] = rig.smr.transform.localToWorldMatrix * rig.smr.sharedMesh.bindposes[i].inverse;

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t == go.transform) continue;
            rig.bones.Add(t);
            if (world.TryGetValue(t, out var m))
            {
                rig.bindWorld[t] = m.rotation;
                rig.bindPos[t] = m.GetColumn(3);
            }
        }
        // bones that are not skinned (e.g. target_character, end bones): derive from the parent's bind pose and the local transform
        foreach (var t in rig.bones)
        {
            if (rig.bindWorld.ContainsKey(t)) continue;
            Quaternion pr = t.parent == go.transform ? Quaternion.identity : (rig.bindWorld.TryGetValue(t.parent, out var q) ? q : t.parent.rotation);
            Vector3 pp = t.parent == go.transform ? Vector3.zero : (rig.bindPos.TryGetValue(t.parent, out var v) ? v : t.parent.position);
            // the local transform stored in the file may be a mid-animation pose for skinned bones, but for unskinned helpers it is fine
            rig.bindWorld[t] = pr * t.localRotation;
            rig.bindPos[t] = pp + pr * Vector3.Scale(t.localPosition, LossyScale(t.parent));
        }
        foreach (var kv in Parts)
        {
            var t = rig.bones.FirstOrDefault(b => kv.Value.Contains(b.name) && rig.bindWorld.ContainsKey(b));
            if (t != null) rig.part[kv.Key] = t;
        }
        rig.hips = rig.part.TryGetValue("Hips", out var h) ? h : null;
        rig.height = rig.part.TryGetValue("Head", out var head) ? rig.bindPos[head].y * 1.1f : 1.75f;
        return rig;
    }

    static Vector3 LossyScale(Transform t) { return t.lossyScale; }

    public static void Release(Rig rig) { if (rig != null && rig.root != null) Object.DestroyImmediate(rig.root); }

    // pose -> local rotation of every bone (and hips local position)
    public static void Solve(Rig rig, Pose pose, Dictionary<Transform, Quaternion> outLocal, out Vector3 hipsLocalPos)
    {
        var dcum = new Dictionary<Transform, Quaternion>();
        var posed = new Dictionary<Transform, Quaternion>();
        var partOf = new Dictionary<Transform, string>();
        foreach (var kv in rig.part) partOf[kv.Value] = kv.Key;

        float s = rig.height / 1.75f;
        var ppos = new Dictionary<Transform, Vector3>();   // posed body-space positions
        var aims = new Dictionary<string, Vector3>(pose.aim);
        foreach (var t in rig.bones)
        {
            Quaternion dp = t.parent != null && dcum.TryGetValue(t.parent, out var d) ? d : Quaternion.identity;
            Quaternion dc = dp;
            if (t == rig.hips) ppos[t] = rig.bindPos[t] + pose.hipsOffset * s;
            else if (t.parent != null && ppos.TryGetValue(t.parent, out var parentPos)) ppos[t] = parentPos + dp * (rig.bindPos[t] - rig.bindPos[t.parent]);
            else ppos[t] = rig.bindPos[t];
            if (partOf.TryGetValue(t, out var pn))
            {
                // IK: when reaching the upper limb, turn the target into aim directions for it and its middle bone
                string side = pn == "LArm" ? "L" : pn == "RArm" ? "R" : pn == "LUpLeg" ? "LLegIK" : pn == "RUpLeg" ? "RLegIK" : null;
                if (side != null && pose.reach.TryGetValue(side, out var rc))
                {
                    string mid = pn == "LArm" ? "LForeArm" : pn == "RArm" ? "RForeArm" : pn == "LUpLeg" ? "LLeg" : "RLeg";
                    string end = pn == "LArm" ? "LHand" : pn == "RArm" ? "RHand" : pn == "LUpLeg" ? "LFoot" : "RFoot";
                    if (rig.part.TryGetValue(mid, out var tm) && rig.part.TryGetValue(end, out var te))
                    {
                        float l1 = (rig.bindPos[tm] - rig.bindPos[t]).magnitude, l2 = (rig.bindPos[te] - rig.bindPos[tm]).magnitude;
                        Vector3 S = ppos[t], T = rc.target * s;
                        if (float.IsNaN(rc.target.y)) T.y = rig.bindPos[te].y;   // feet: keep their rest height
                        Vector3 toT = T - S; float dist = Mathf.Clamp(toT.magnitude, Mathf.Abs(l1 - l2) + 1e-3f, (l1 + l2) * 0.9995f);
                        Vector3 n = toT.normalized;
                        float ca = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
                        Vector3 perp = Vector3.ProjectOnPlane(rc.pole, n); if (perp.sqrMagnitude < 1e-6f) perp = Vector3.ProjectOnPlane(Vector3.down, n);
                        perp.Normalize();
                        Vector3 elbowDir = n * ca + perp * Mathf.Sqrt(1f - ca * ca);
                        Vector3 E = S + elbowDir * l1;
                        aims[pn] = elbowDir; aims[mid] = (S + n * dist - E).normalized;
                    }
                }
                if (aims.TryGetValue(pn, out var aim) && AimChild.TryGetValue(pn, out var cn) && rig.part.TryGetValue(cn, out var child))
                {
                    Vector3 rest = (rig.bindPos[child] - rig.bindPos[t]).normalized;
                    Vector3 now = dp * rest;
                    dc = Quaternion.FromToRotation(now, aim) * dp;
                }
                if (pose.rot.TryGetValue(pn, out var e)) dc = dc * Quaternion.Euler(e);
                if (pose.twist.TryGetValue(pn, out var tw))
                {
                    // twist axis: the bone's own length if it aims at a child, else its parent's (hands continue the forearm)
                    Vector3 axis;
                    if (AimChild.TryGetValue(pn, out var cn2) && rig.part.TryGetValue(cn2, out var c2)) axis = dc * (rig.bindPos[c2] - rig.bindPos[t]).normalized;
                    else axis = dp * (rig.bindPos[t] - rig.bindPos[t.parent]).normalized;
                    Vector3 a = Vector3.ProjectOnPlane(dc * tw.axis, axis), b = Vector3.ProjectOnPlane(tw.dir, axis);
                    if (a.sqrMagnitude > 1e-6f && b.sqrMagnitude > 1e-6f) dc = Quaternion.AngleAxis(Vector3.SignedAngle(a, b, axis), axis) * dc;
                }
            }
            dcum[t] = dc;
            posed[t] = dc * rig.bindWorld[t];
            Quaternion parentPosed = t.parent == rig.root.transform || t.parent == null ? Quaternion.identity
                : (posed.TryGetValue(t.parent, out var pq) ? pq : rig.bindWorld[t.parent]);
            outLocal[t] = Quaternion.Inverse(parentPosed) * posed[t];
        }

        hipsLocalPos = Vector3.zero;
        if (rig.hips != null)
        {
            Vector3 world = rig.bindPos[rig.hips] + pose.hipsOffset * s;
            var parent = rig.hips.parent;
            Quaternion pr = parent == rig.root.transform ? Quaternion.identity : posed[parent];
            Vector3 pp = parent == rig.root.transform ? Vector3.zero : rig.bindPos[parent];
            Vector3 ls = parent.lossyScale;
            Vector3 local = Quaternion.Inverse(pr) * (world - pp);
            hipsLocalPos = new Vector3(local.x / ls.x, local.y / ls.y, local.z / ls.z);
        }
    }

    static float EaseT(float t, Ease e)
    {
        switch (e)
        {
            case Ease.In: return t * t * t;
            case Ease.Out: return 1f - Mathf.Pow(1f - t, 3f);
            case Ease.Linear: return t;
            case Ease.Snap: return 1f - Mathf.Pow(1f - t, 5f);
            default: return t * t * (3f - 2f * t);
        }
    }

    // bake keys into a clip. loop = last key should equal the first.
    public static AnimationClip Bake(Rig rig, string name, List<Key> keys, bool loop, float fps = 60f)
    {
        keys = keys.OrderBy(k => k.time).ToList();
        float len = keys[keys.Count - 1].time;
        var solved = new List<(Dictionary<Transform, Quaternion> rot, Vector3 hips)>();
        foreach (var k in keys)
        {
            var d = new Dictionary<Transform, Quaternion>();
            Solve(rig, k.pose, d, out var hp);
            solved.Add((d, hp));
        }

        var clip = new AnimationClip { name = name, frameRate = fps };
        int frames = Mathf.Max(2, Mathf.RoundToInt(len * fps) + 1);
        var animated = rig.bones.Where(b => rig.bindWorld.ContainsKey(b)).ToList();
        var curves = new Dictionary<Transform, AnimationCurve[]>();
        foreach (var b in animated) curves[b] = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
        var hipsC = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
        var last = new Dictionary<Transform, Quaternion>();

        for (int f = 0; f < frames; f++)
        {
            float t = len * f / (frames - 1);
            int i = 0;
            while (i < keys.Count - 2 && t > keys[i + 1].time) i++;
            float span = Mathf.Max(1e-4f, keys[i + 1].time - keys[i].time);
            float u = EaseT(Mathf.Clamp01((t - keys[i].time) / span), keys[i + 1].ease);
            foreach (var b in animated)
            {
                Quaternion q = Quaternion.Slerp(solved[i].rot[b], solved[i + 1].rot[b], u);
                if (last.TryGetValue(b, out var lq) && Quaternion.Dot(lq, q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                last[b] = q;
                var c = curves[b];
                c[0].AddKey(t, q.x); c[1].AddKey(t, q.y); c[2].AddKey(t, q.z); c[3].AddKey(t, q.w);
            }
            Vector3 hp = Vector3.Lerp(solved[i].hips, solved[i + 1].hips, u);
            hipsC[0].AddKey(t, hp.x); hipsC[1].AddKey(t, hp.y); hipsC[2].AddKey(t, hp.z);
        }

        foreach (var b in animated)
        {
            string path = rig.Path(b);
            var c = curves[b];
            clip.SetCurve(path, typeof(Transform), "localRotation.x", c[0]);
            clip.SetCurve(path, typeof(Transform), "localRotation.y", c[1]);
            clip.SetCurve(path, typeof(Transform), "localRotation.z", c[2]);
            clip.SetCurve(path, typeof(Transform), "localRotation.w", c[3]);
        }
        if (rig.hips != null)
        {
            string hpth = rig.Path(rig.hips);
            clip.SetCurve(hpth, typeof(Transform), "localPosition.x", hipsC[0]);
            clip.SetCurve(hpth, typeof(Transform), "localPosition.y", hipsC[1]);
            clip.SetCurve(hpth, typeof(Transform), "localPosition.z", hipsC[2]);
        }
        clip.EnsureQuaternionContinuity();
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = loop;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        return clip;
    }

    // copy a working clip (e.g. Running) onto another rig with the same bone paths; hips height rescaled
    public static AnimationClip Retarget(Rig target, string sourceFbx, string clipSuffix, string name, float speed = 1f)
    {
        var src = AssetDatabase.LoadAllAssetsAtPath(sourceFbx).OfType<AnimationClip>().First(c => c.name.EndsWith(clipSuffix) && !c.name.StartsWith("__"));
        var srcRig = LoadRig(sourceFbx);
        try
        {
            float ratio = target.hips != null && srcRig.hips != null ? target.bindPos[target.hips].y / srcRig.bindPos[srcRig.hips].y : 1f;
            var clip = new AnimationClip { name = name, frameRate = 60 };
            foreach (var b in AnimationUtility.GetCurveBindings(src))
            {
                if (b.type != typeof(Transform)) continue;
                var t = target.root.transform.Find(b.path);
                if (t == null) continue;
                if (b.propertyName.StartsWith("m_LocalScale")) continue;
                var cv = AnimationUtility.GetEditorCurve(src, b);
                bool isHipsPos = t == target.hips && b.propertyName.StartsWith("m_LocalPosition");
                if (b.propertyName.StartsWith("m_LocalPosition") && !isHipsPos) continue;   // keep the target's own bone lengths
                var keys = cv.keys;
                for (int i = 0; i < keys.Length; i++)
                {
                    keys[i].time /= speed; keys[i].inTangent *= speed; keys[i].outTangent *= speed;
                    if (isHipsPos)
                    {
                        // keep the target's own hips height; only scale the motion around the source's rest position
                        float srcRest = srcRig.hips.localPosition[Axis(b.propertyName)];
                        float tgtRest = target.hips.localPosition[Axis(b.propertyName)];
                        keys[i].value = tgtRest + (keys[i].value - srcRest) * ratio;
                        keys[i].inTangent *= ratio; keys[i].outTangent *= ratio;
                    }
                }
                cv.keys = keys;
                AnimationUtility.SetEditorCurve(clip, b, cv);
            }
            var s = AnimationUtility.GetAnimationClipSettings(clip); s.loopTime = true; AnimationUtility.SetAnimationClipSettings(clip, s);
            return clip;
        }
        finally { Release(srcRig); }
    }

    static int Axis(string prop) { return prop.EndsWith(".x") ? 0 : prop.EndsWith(".y") ? 1 : 2; }

    public static AnimationClip Save(AnimationClip clip, string folder)
    {
        if (!AssetDatabase.IsValidFolder(folder))
        {
            var parent = System.IO.Path.GetDirectoryName(folder).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(parent)) Save(null, parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(folder));
        }
        if (clip == null) return null;
        string path = folder + "/" + clip.name + ".anim";
        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (existing != null) { EditorUtility.CopySerialized(clip, existing); EditorUtility.SetDirty(existing); return existing; }
        AssetDatabase.CreateAsset(clip, path);
        return clip;
    }
}
#endif
