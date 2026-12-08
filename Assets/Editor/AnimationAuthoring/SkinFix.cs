#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// Repairs Meshy auto-skinning so that hand-authored poses deform cleanly:
// the auto-rigger glues capes and held props to whatever bone is nearest, so raising an arm drags the cape with it.
public static class SkinFix
{
    // mesh islands (welded by position) with bounds and their dominant bones, written to Temp/islands.txt
    public static string Analyze(string modelPath)
    {
        var go = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(modelPath));
        try
        {
            var smr = go.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r => r.bones.Length).First();
            var mesh = smr.sharedMesh;
            var isl = Islands(mesh, out int count);
            var v = BindSpace(smr, mesh);
            var w = mesh.boneWeights;
            var sb = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                var idx = Enumerable.Range(0, v.Length).Where(k => isl[k] == i).ToList();
                var b = new Bounds(v[idx[0]], Vector3.zero); foreach (var k in idx) b.Encapsulate(v[k]);
                var bones = new Dictionary<int, float>();
                foreach (var k in idx)
                {
                    Add(bones, w[k].boneIndex0, w[k].weight0); Add(bones, w[k].boneIndex1, w[k].weight1);
                    Add(bones, w[k].boneIndex2, w[k].weight2); Add(bones, w[k].boneIndex3, w[k].weight3);
                }
                sb.AppendLine("island " + i + " verts=" + idx.Count + " center=" + b.center.ToString("F2") + " size=" + b.size.ToString("F2") + " bones: " +
                    string.Join(", ", bones.OrderByDescending(x => x.Value).Take(5).Select(x => smr.bones[x.Key].name.Replace("mixamorig:", "") + " " + (x.Value / idx.Count).ToString("F2"))));
            }
            File.WriteAllText("Temp/islands.txt", sb.ToString());
            return "Temp/islands.txt islands=" + count + " verts=" + v.Length;
        }
        finally { Object.DestroyImmediate(go); }
    }

    // csv of every vertex: x,y,z,bone0,w0,bone1,w1,... in model space
    public static string Dump(string modelPath)
    {
        var go = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(modelPath));
        try
        {
            var smr = go.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r => r.bones.Length).First();
            var v = BindSpace(smr, smr.sharedMesh); var w = smr.sharedMesh.boneWeights;
            var sb = new StringBuilder();
            System.Func<int, string> n = i => smr.bones[i].name.Replace("mixamorig:", "");
            for (int i = 0; i < v.Length; i++)
                sb.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F4},{1:F4},{2:F4},{3},{4:F3},{5},{6:F3},{7},{8:F3},{9},{10:F3}",
                    v[i].x, v[i].y, v[i].z, n(w[i].boneIndex0), w[i].weight0, n(w[i].boneIndex1), w[i].weight1, n(w[i].boneIndex2), w[i].weight2, n(w[i].boneIndex3), w[i].weight3));
            File.WriteAllText("Temp/verts.csv", sb.ToString());
            return "Temp/verts.csv";
        }
        finally { Object.DestroyImmediate(go); }
    }

    public const string HuntressModel = "Assets/Boss 2/Meshy_AI_Shadowthorn_Huntress_biped_Animation_Stand_and_Drink_withSkin.fbx";
    public const string HuntressMesh = "Assets/Animations/Authored/Huntress/Huntress_Reskinned.asset";

    // Huntress: drop the baked arrow, bind the bow rigidly to the left hand, pull far-away weights off the arms.
    // Returns the bow tips and grip in LeftHand bind space ("tipA;tipB;grip").
    public static string Huntress(string unused)
    {
        var go = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(HuntressModel));
        try
        {
            var smr = go.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r => r.bones.Length).First();
            var src = smr.sharedMesh;
            var mesh = Object.Instantiate(src); mesh.name = "Huntress_Reskinned";
            var v = BindSpace(smr, src);
            var w = src.boneWeights;
            var bindPos = BonePositions(smr, src);
            int Bone(string n) => System.Array.FindIndex(smr.bones, b => b != null && b.name == "mixamorig:" + n);
            Vector3 BP(string n) => bindPos[Bone(n)];
            int lHand = Bone("LeftHand");

            // baked arrow: the head plus a thin cylinder along its shaft
            var headC = new Vector3(-0.432f, 0.512f, 0.157f); var dir = new Vector3(0.582f, 0.813f, 0f).normalized;
            var arrow = new bool[v.Length]; var bow = new bool[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var p = v[i];
                Vector3 rel = p - headC; float t = Vector3.Dot(rel, dir); float d = (rel - t * dir).magnitude;
                if ((p.x < -0.35f && p.y < 0.62f && p.z > 0.08f) || (d < 0.02f && t > -0.16f && t < 0.95f && p.z > 0.1f)) arrow[i] = true;
                else if ((p.x < -0.36f && p.y > 0.8f && p.y < 1.4f && p.z > -0.15f) || (p.z > 0.2f && p.y > 0.5f && p.y < 0.85f)) bow[i] = true;
            }

            // grow the bow across its grip: neighbours near the hand that are not forearm or body
            {
                var nb0 = Neighbours(src);
                Vector3 hand = BP("LeftHand"), fore = BP("LeftForeArm");
                Vector3 hips = BP("Hips"), chest = BP("Spine2");
                float SD(Vector3 p, Vector3 a, Vector3 b) { var ab = b - a; float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude); return (a + ab * t - p).magnitude; }
                for (int it = 0; it < 40; it++)
                {
                    var add = new List<int>();
                    for (int i = 0; i < v.Length; i++)
                    {
                        if (!bow[i]) continue;
                        foreach (int j in nb0[i])
                        {
                            if (bow[j] || arrow[j]) continue;
                            var q = v[j];
                            if ((q - hand).magnitude > 0.28f) continue;
                            if (SD(q, fore, hand) < 0.05f) continue;
                            if (SD(q, hips, chest) < 0.17f) continue;
                            add.Add(j);
                        }
                    }
                    if (add.Count == 0) break;
                    foreach (int j in add) bow[j] = true;
                }
            }

            // segments for distance tests
            var segs = new List<(int bone, Vector3 a, Vector3 b, float max, bool arm)>();
            void Seg(string bn, string a, string b, float max, bool arm = false) { int k = Bone(bn); if (k >= 0) segs.Add((k, BP(a), BP(b), max, arm)); }
            Seg("Hips", "Hips", "Spine", 0.3f); Seg("Spine", "Spine", "Spine1", 0.3f); Seg("Spine1", "Spine1", "Spine2", 0.3f); Seg("Spine2", "Spine2", "Neck", 0.3f);
            Seg("Neck", "Neck", "Head", 0.2f); Seg("Head", "Head", "HeadTop_End", 0.3f);
            foreach (var s in new[] { "Left", "Right" })
            {
                Seg(s + "Shoulder", s + "Shoulder", s + "Arm", 0.09f, true);
                Seg(s + "Arm", s + "Arm", s + "ForeArm", 0.075f, true);
                Seg(s + "ForeArm", s + "ForeArm", s + "Hand", 0.07f, true);
                int hk = Bone(s + "Hand"); var hp = BP(s + "Hand"); var fd = (hp - BP(s + "ForeArm")).normalized;
                segs.Add((hk, hp, hp + fd * 0.09f, 0.085f, true));
                Seg(s + "UpLeg", s + "UpLeg", s + "Leg", 0.22f); Seg(s + "Leg", s + "Leg", s + "Foot", 0.18f); Seg(s + "Foot", s + "Foot", s + "ToeBase", 0.15f);
                Seg(s + "ToeBase", s + "ToeBase", s + "Toe_End", 0.12f);
            }
            float SegDist(Vector3 p, Vector3 a, Vector3 b) { var ab = b - a; float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude)); return (a + ab * t - p).magnitude; }
            var segOf = new Dictionary<int, List<int>>();
            for (int k = 0; k < segs.Count; k++) { if (!segOf.ContainsKey(segs[k].bone)) segOf[segs[k].bone] = new List<int>(); segOf[segs[k].bone].Add(k); }

            int moved = 0;
            for (int i = 0; i < v.Length; i++)
            {
                if (bow[i] || arrow[i]) { w[i] = new BoneWeight { boneIndex0 = lHand, weight0 = 1f }; continue; }
                var p = v[i];
                var acc = new Dictionary<int, float>();
                int[] bi = { w[i].boneIndex0, w[i].boneIndex1, w[i].boneIndex2, w[i].boneIndex3 };
                float[] wi = { w[i].weight0, w[i].weight1, w[i].weight2, w[i].weight3 };
                for (int j = 0; j < 4; j++)
                {
                    if (wi[j] <= 0f) continue;
                    int target = bi[j];
                    int owner = Owner(smr, bi[j]);
                    if (segOf.TryGetValue(owner, out var list))
                    {
                        float dmin = list.Min(k => SegDist(p, segs[k].a, segs[k].b));
                        float max = segs[list[0]].max;
                        float nonArm = float.MaxValue;
                        if (segs[list[0]].arm) foreach (var sg in segs) if (!sg.arm) nonArm = Mathf.Min(nonArm, SegDist(p, sg.a, sg.b));
                        if (dmin > max || dmin > nonArm * 0.8f)
                        {
                            // nearest non-arm segment takes this weight
                            float best = float.MaxValue;
                            foreach (var sg in segs) { if (sg.arm) continue; float dd = SegDist(p, sg.a, sg.b); if (dd < best) { best = dd; target = sg.bone; } }
                            moved++;
                        }
                    }
                    acc.TryGetValue(target, out var x); acc[target] = x + wi[j];
                }
                var top = acc.OrderByDescending(kv => kv.Value).Take(4).ToList();
                float sum = top.Sum(kv => kv.Value);
                var nb = new BoneWeight();
                for (int j = 0; j < top.Count; j++)
                {
                    float ww = top[j].Value / sum;
                    if (j == 0) { nb.boneIndex0 = top[j].Key; nb.weight0 = ww; }
                    if (j == 1) { nb.boneIndex1 = top[j].Key; nb.weight1 = ww; }
                    if (j == 2) { nb.boneIndex2 = top[j].Key; nb.weight2 = ww; }
                    if (j == 3) { nb.boneIndex3 = top[j].Key; nb.weight3 = ww; }
                }
                w[i] = nb;
            }
            // smooth weights over the surface so that boundaries blend instead of tearing (bow stays rigid)
            var nbr = Neighbours(src);
            var dense = new Dictionary<int, float>[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var d = new Dictionary<int, float>();
                Add(d, w[i].boneIndex0, w[i].weight0); Add(d, w[i].boneIndex1, w[i].weight1); Add(d, w[i].boneIndex2, w[i].weight2); Add(d, w[i].boneIndex3, w[i].weight3);
                dense[i] = d;
            }
            for (int it = 0; it < 3; it++)
            {
                var next = new Dictionary<int, float>[v.Length];
                for (int i = 0; i < v.Length; i++)
                {
                    if (bow[i] || arrow[i] || nbr[i].Count == 0) { next[i] = dense[i]; continue; }
                    var d = new Dictionary<int, float>();
                    foreach (var kv in dense[i]) Add(d, kv.Key, kv.Value * 0.5f);
                    float share = 0.5f / nbr[i].Count;
                    foreach (int j in nbr[i]) { if (bow[j] || arrow[j]) { foreach (var kv in dense[i]) Add(d, kv.Key, kv.Value * share); continue; } foreach (var kv in dense[j]) Add(d, kv.Key, kv.Value * share); }
                    next[i] = d;
                }
                dense = next;
            }
            for (int i = 0; i < v.Length; i++)
            {
                if (bow[i] || arrow[i]) continue;
                var top = dense[i].OrderByDescending(kv => kv.Value).Take(4).ToList();
                float sum = top.Sum(kv => kv.Value);
                var nb = new BoneWeight();
                for (int j = 0; j < top.Count; j++)
                {
                    float ww = top[j].Value / sum;
                    if (j == 0) { nb.boneIndex0 = top[j].Key; nb.weight0 = ww; }
                    if (j == 1) { nb.boneIndex1 = top[j].Key; nb.weight1 = ww; }
                    if (j == 2) { nb.boneIndex2 = top[j].Key; nb.weight2 = ww; }
                    if (j == 3) { nb.boneIndex3 = top[j].Key; nb.weight3 = ww; }
                }
                w[i] = nb;
            }
            mesh.boneWeights = w;

            // drop triangles that touch the baked arrow
            int removed = 0;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                var tris = mesh.GetTriangles(sm); var keep = new List<int>(tris.Length);
                for (int t = 0; t < tris.Length; t += 3)
                {
                    if (arrow[tris[t]] || arrow[tris[t + 1]] || arrow[tris[t + 2]]) { removed++; continue; }
                    if (unused == "nobow" && (bow[tris[t]] || bow[tris[t + 1]] || bow[tris[t + 2]])) { removed++; continue; }
                    int nb = (bow[tris[t]] ? 1 : 0) + (bow[tris[t + 1]] ? 1 : 0) + (bow[tris[t + 2]] ? 1 : 0);
                    if (nb > 0 && nb < 3)
                    {
                        // a bridge between the bow and the body: keep it only at the grip, where both move with the hand
                        Vector3 hand = BP("LeftHand");
                        bool atGrip = (v[tris[t]] - hand).magnitude < 0.09f && (v[tris[t + 1]] - hand).magnitude < 0.09f && (v[tris[t + 2]] - hand).magnitude < 0.09f;
                        if (!atGrip) { removed++; continue; }
                    }
                    keep.Add(tris[t]); keep.Add(tris[t + 1]); keep.Add(tris[t + 2]);
                }
                mesh.SetTriangles(keep, sm);
            }

            // bow tips: extremes of the bow vertices along its long axis
            var bowPts = Enumerable.Range(0, v.Length).Where(i => bow[i]).Select(i => v[i]).ToList();
            Vector3 tipA = bowPts.OrderBy(q => q.y - q.x).First();     // lower, right side, in front
            Vector3 tipB = bowPts.OrderByDescending(q => q.y - q.x).First();   // upper, left
            // model space -> left hand local (bind): bindpose * meshLocal; meshLocal = inverse(root->smr) * model
            var modelToMesh = (go.transform.worldToLocalMatrix * smr.transform.localToWorldMatrix).inverse;
            var toHand = src.bindposes[lHand] * modelToMesh;
            Vector3 grip = BP("LeftHand");
            string F(Vector3 q) => q.x.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "," + q.y.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "," + q.z.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            string res = F(toHand.MultiplyPoint3x4(tipA)) + ";" + F(toHand.MultiplyPoint3x4(tipB)) + ";" + F(toHand.MultiplyPoint3x4(grip));

            PoseBaker.Save(null, System.IO.Path.GetDirectoryName(HuntressMesh).Replace('\\', '/'));
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(HuntressMesh);
            if (existing != null) { EditorUtility.CopySerialized(mesh, existing); EditorUtility.SetDirty(existing); } else AssetDatabase.CreateAsset(mesh, HuntressMesh);
            AssetDatabase.SaveAssets();
            File.WriteAllText("Temp/bowtips.txt", res);
            return "arrowVerts=" + arrow.Count(b => b) + " bowVerts=" + bow.Count(b => b) + " weightsMoved=" + moved + " trisRemoved=" + removed + " tips(handLocal)=" + res + " modelTips=" + F(tipA) + " | " + F(tipB);
        }
        finally { Object.DestroyImmediate(go); }
    }

    // helper bones (Bone_xxx) count as their nearest mixamorig ancestor
    static int Owner(SkinnedMeshRenderer smr, int bone)
    {
        var t = smr.bones[bone];
        while (t != null && !t.name.StartsWith("mixamorig:")) t = t.parent;
        if (t == null) return bone;
        int k = System.Array.IndexOf(smr.bones, t);
        return k >= 0 ? k : bone;
    }

    // vertex neighbours through triangles, with vertices at the same position welded
    public static List<int>[] Neighbours(Mesh mesh)
    {
        var verts = mesh.vertices;
        var rep = new int[verts.Length];
        var weld = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < verts.Length; i++)
        {
            var key = Vector3Int.RoundToInt(verts[i] * 100000f);
            if (!weld.TryGetValue(key, out int j)) { weld[key] = i; j = i; }
            rep[i] = j;
        }
        var setR = new Dictionary<int, HashSet<int>>();
        var tris = mesh.triangles;
        for (int t = 0; t < tris.Length; t += 3)
            for (int a = 0; a < 3; a++)
            {
                int u = rep[tris[t + a]], q = rep[tris[t + (a + 1) % 3]];
                if (u == q) continue;
                if (!setR.TryGetValue(u, out var su)) setR[u] = su = new HashSet<int>(); su.Add(q);
                if (!setR.TryGetValue(q, out var sq)) setR[q] = sq = new HashSet<int>(); sq.Add(u);
            }
        var res = new List<int>[verts.Length];
        for (int i = 0; i < verts.Length; i++) res[i] = setR.TryGetValue(rep[i], out var st) ? st.ToList() : new List<int>();
        return res;
    }

    // Generic repair for the Meshy biped rigs: "modelPath|outMeshPath|propHands" (propHands: "", "R", "L" or "LR").
    // Held weapons are found by flooding the surface outward from each listed hand (away from the forearm and body)
    // and bound rigidly to that hand; then far-away arm weights move to the torso/legs and the seams are smoothed.
    public static string Generic(string arg)
    {
        var a = arg.Split('|');
        string modelPath = a[0], outPath = a[1], hands = a.Length > 2 ? a[2] : "";
        float propReach = a.Length > 3 ? float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture) : 1.6f;
        var go = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(modelPath));
        try
        {
            var smr = go.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r => r.bones.Length).First();
            var src = smr.sharedMesh;
            var mesh = Object.Instantiate(src); mesh.name = System.IO.Path.GetFileNameWithoutExtension(outPath);
            var v = BindSpace(smr, src);
            var w = src.boneWeights;
            var bindPos = BonePositions(smr, src);
            int Bone(string n) => System.Array.FindIndex(smr.bones, b => b != null && b.name == "mixamorig:" + n);
            Vector3 BP(string n) => bindPos[Bone(n)];
            float SD(Vector3 p, Vector3 x, Vector3 y) { var ab = y - x; float t = Mathf.Clamp01(Vector3.Dot(p - x, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude)); return (x + ab * t - p).magnitude; }
            var nb0 = Neighbours(src);

            var segs = new List<(int bone, Vector3 a, Vector3 b, float max, bool arm)>();
            void Seg(string bn, string x, string y, float max, bool arm = false) { int k = Bone(bn); if (k >= 0 && Bone(x) >= 0 && Bone(y) >= 0) segs.Add((k, BP(x), BP(y), max, arm)); }
            Seg("Hips", "Hips", "Spine", 0.3f); Seg("Spine", "Spine", "Spine1", 0.3f); Seg("Spine1", "Spine1", "Spine2", 0.3f); Seg("Spine2", "Spine2", "Neck", 0.3f);
            Seg("Neck", "Neck", "Head", 0.2f); Seg("Head", "Head", "HeadTop_End", 0.3f);
            foreach (var sd in new[] { "Left", "Right" })
            {
                Seg(sd + "Shoulder", sd + "Shoulder", sd + "Arm", 0.09f, true);
                Seg(sd + "Arm", sd + "Arm", sd + "ForeArm", 0.075f, true);
                Seg(sd + "ForeArm", sd + "ForeArm", sd + "Hand", 0.07f, true);
                int hk = Bone(sd + "Hand"); var hp = BP(sd + "Hand"); var fd = (hp - BP(sd + "ForeArm")).normalized;
                segs.Add((hk, hp, hp + fd * 0.08f, 0.085f, true));
                Seg(sd + "UpLeg", sd + "UpLeg", sd + "Leg", 0.22f); Seg(sd + "Leg", sd + "Leg", sd + "Foot", 0.18f); Seg(sd + "Foot", sd + "Foot", sd + "ToeBase", 0.15f);
                Seg(sd + "ToeBase", sd + "ToeBase", sd + "Toe_End", 0.12f);
            }
            float BodyDist(Vector3 p) { float d = float.MaxValue; foreach (var sg in segs) if (!sg.arm) d = Mathf.Min(d, SD(p, sg.a, sg.b)); return d; }

            // held props: anything the auto-rigger already bound (almost) fully to a hand stays rigid on it
            float bulk = propReach;   // 4th argument: arm thickness factor for bulky armour
            var prop = new int[v.Length]; for (int i = 0; i < v.Length; i++) prop[i] = -1;
            int lh = Bone("LeftHand"), rh = Bone("RightHand");
            for (int i = 0; i < v.Length; i++)
            {
                int o = Owner(smr, w[i].boneIndex0);
                if (w[i].weight0 >= 0.85f && (o == lh || o == rh)) prop[i] = o;
            }
            string report = "handRigid=" + prop.Count(x => x >= 0) + " ";
            foreach (var sg in segs)
            {
                var ds = Enumerable.Range(0, v.Length).Where(i => w[i].weight0 > 0.8f && Owner(smr, w[i].boneIndex0) == sg.bone).Select(i => SD(v[i], sg.a, sg.b)).OrderBy(x => x).ToList();
                if (ds.Count > 0) report += smr.bones[sg.bone].name.Replace("mixamorig:", "") + ":n" + ds.Count + ",med" + ds[ds.Count / 2].ToString("F3") + ",p90 " + ds[ds.Count * 9 / 10].ToString("F3") + " ";
            }
            float backZ = BP("Spine1").z - 0.07f;
            int moved = 0;
            var changed = new bool[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                if (prop[i] >= 0) { w[i] = new BoneWeight { boneIndex0 = prop[i], weight0 = 1f }; continue; }
                var p = v[i];
                var acc = new Dictionary<int, float>();
                int[] bi = { w[i].boneIndex0, w[i].boneIndex1, w[i].boneIndex2, w[i].boneIndex3 };
                float[] wi = { w[i].weight0, w[i].weight1, w[i].weight2, w[i].weight3 };
                for (int j = 0; j < 4; j++)
                {
                    if (wi[j] <= 0f) continue;
                    int target = bi[j];
                    int owner = Owner(smr, bi[j]);
                    var list = Enumerable.Range(0, segs.Count).Where(k => segs[k].bone == owner).ToList();
                    if (list.Count > 0)
                    {
                        float dmin = list.Min(k => SD(p, segs[k].a, segs[k].b));
                        bool arm = segs[list[0]].arm;
                        bool cape = arm && p.z < backZ && p.y < BP("Neck").y && dmin > 0.06f;
                        bool off = false;
                        if (arm)
                        {
                            string sd = smr.bones[owner].name.Contains("Left") ? "Left" : "Right";
                            Vector3 sh = BP(sd + "Arm"), el = BP(sd + "ForeArm"), wr = BP(sd + "Hand");
                            float tube = Mathf.Min(SD(p, sh, el) / 0.14f, Mathf.Min(SD(p, el, wr) / 0.11f, (p - wr).magnitude / 0.13f)) * (1.6f / bulk);
                            Vector3 ax = (wr - el); float t = Vector3.Dot(p - el, ax) / ax.sqrMagnitude;
                            bool beyondHand = t > 0.9f && (p - wr).magnitude < 1.4f;
                            off = tube > 1f && !beyondHand;
                        }
                        if (cape || off || (!arm && dmin > segs[list[0]].max))
                        {
                            float best = float.MaxValue;
                            foreach (var sg in segs) { if (sg.arm) continue; float dd = SD(p, sg.a, sg.b); if (dd < best) { best = dd; target = sg.bone; } }
                            moved++; changed[i] = true;
                        }
                    }
                    acc.TryGetValue(target, out var x); acc[target] = x + wi[j];
                }
                if (changed[i]) w[i] = Pack(acc);
            }
            // smooth (props stay rigid)
            var dense = new Dictionary<int, float>[v.Length];
            for (int i = 0; i < v.Length; i++) { var d = new Dictionary<int, float>(); Add(d, w[i].boneIndex0, w[i].weight0); Add(d, w[i].boneIndex1, w[i].weight1); Add(d, w[i].boneIndex2, w[i].weight2); Add(d, w[i].boneIndex3, w[i].weight3); dense[i] = d; }
            for (int it = 0; it < 3; it++)
            {
                var next = new Dictionary<int, float>[v.Length];
                for (int i = 0; i < v.Length; i++)
                {
                    if (prop[i] >= 0 || !changed[i] || nb0[i].Count == 0) { next[i] = dense[i]; continue; }
                    var d = new Dictionary<int, float>();
                    foreach (var kv in dense[i]) Add(d, kv.Key, kv.Value * 0.5f);
                    float share = 0.5f / nb0[i].Count;
                    foreach (int j in nb0[i]) { var dj = prop[j] >= 0 ? dense[i] : dense[j]; foreach (var kv in dj) Add(d, kv.Key, kv.Value * share); }
                    next[i] = d;
                }
                dense = next;
            }
            for (int i = 0; i < v.Length; i++) if (prop[i] < 0 && changed[i]) w[i] = Pack(dense[i]);
            mesh.boneWeights = w;

            // cut triangles that bridge a prop and the body (they would stretch)
            int removed = 0;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                var tris = mesh.GetTriangles(sm); var keep = new List<int>(tris.Length);
                for (int t = 0; t < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    bool mixed = (prop[i0] >= 0 || prop[i1] >= 0 || prop[i2] >= 0) && !(prop[i0] >= 0 && prop[i1] >= 0 && prop[i2] >= 0);
                    if (mixed)
                    {
                        int hb = prop[i0] >= 0 ? prop[i0] : prop[i1] >= 0 ? prop[i1] : prop[i2];
                        Vector3 hand = bindPos[hb];
                        bool atGrip = (v[i0] - hand).magnitude < 0.09f && (v[i1] - hand).magnitude < 0.09f && (v[i2] - hand).magnitude < 0.09f;
                        if (!atGrip) { removed++; continue; }
                    }
                    keep.Add(i0); keep.Add(i1); keep.Add(i2);
                }
                mesh.SetTriangles(keep, sm);
            }

            PoseBaker.Save(null, System.IO.Path.GetDirectoryName(outPath).Replace('\\', '/'));
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(outPath);
            if (existing != null) { EditorUtility.CopySerialized(mesh, existing); EditorUtility.SetDirty(existing); } else AssetDatabase.CreateAsset(mesh, outPath);
            AssetDatabase.SaveAssets();
            foreach (var hb in new[] { lh, rh })
            {
                Vector3 hp0 = bindPos[hb]; float best = 0; Vector3 tip = hp0;
                for (int k = 0; k < v.Length; k++) { var ww = src.boneWeights[k]; if (Owner(smr, ww.boneIndex0) == hb && ww.weight0 > 0.5f && (v[k] - hp0).magnitude > best) { best = (v[k] - hp0).magnitude; tip = v[k]; } }
                report += smr.bones[hb].name.Replace("mixamorig:", "") + " pos=" + hp0.ToString("F2") + " far=" + tip.ToString("F2") + " len=" + best.ToString("F2") + " dir=" + (tip - hp0).normalized.ToString("F2") + " ";
            }
            return outPath + " " + report + "weightsMoved=" + moved + " trisRemoved=" + removed;
        }
        finally { Object.DestroyImmediate(go); }
    }

    static BoneWeight Pack(Dictionary<int, float> acc)
    {
        var top = acc.OrderByDescending(kv => kv.Value).Take(4).ToList();
        float sum = top.Sum(kv => kv.Value);
        var nb = new BoneWeight();
        for (int j = 0; j < top.Count; j++)
        {
            float ww = top[j].Value / sum;
            if (j == 0) { nb.boneIndex0 = top[j].Key; nb.weight0 = ww; }
            if (j == 1) { nb.boneIndex1 = top[j].Key; nb.weight1 = ww; }
            if (j == 2) { nb.boneIndex2 = top[j].Key; nb.weight2 = ww; }
            if (j == 3) { nb.boneIndex3 = top[j].Key; nb.weight3 = ww; }
        }
        return nb;
    }

    // bind position of each bone in model space
    public static Vector3[] BonePositions(SkinnedMeshRenderer smr, Mesh mesh)
    {
        var root = smr.transform.root;
        var m = root.worldToLocalMatrix * smr.transform.localToWorldMatrix;
        var r = new Vector3[smr.bones.Length];
        for (int i = 0; i < r.Length; i++) r[i] = (m * mesh.bindposes[i].inverse).GetColumn(3);
        return r;
    }

    // vertices that end up far from their rest place at time t of a clip (to find bad weights)
    public static string Movers(string arg)
    {
        var a = arg.Split('|');
        var go = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(a[0]));
        try
        {
            var smr = go.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r => r.bones.Length).First();
            smr.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(a[1]);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(a[2]);
            var rest = BindSpace(smr, smr.sharedMesh);
            clip.SampleAnimation(go, float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture));
            var baked = new Mesh(); smr.BakeMesh(baked, true);
            var m = go.transform.worldToLocalMatrix * smr.transform.localToWorldMatrix;
            var bv = baked.vertices; var w = smr.sharedMesh.boneWeights;
            var sb = new StringBuilder();
            float lowY = float.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture);
            for (int i = 0; i < bv.Length; i++)
            {
                if (rest[i].y > lowY) continue;
                var p = m.MultiplyPoint3x4(bv[i]);
                if ((p - rest[i]).magnitude < 0.25f) continue;
                sb.AppendLine(i + " rest=" + rest[i].ToString("F2") + " now=" + p.ToString("F2") + " " + smr.bones[w[i].boneIndex0].name + ":" + w[i].weight0.ToString("F2") + " " + smr.bones[w[i].boneIndex1].name + ":" + w[i].weight1.ToString("F2") + " " + smr.bones[w[i].boneIndex2].name + ":" + w[i].weight2.ToString("F2"));
            }
            File.WriteAllText("Temp/movers.txt", sb.ToString());
            return "Temp/movers.txt lines=" + sb.ToString().Length;
        }
        finally { Object.DestroyImmediate(go); }
    }

    static void Add(Dictionary<int, float> d, int k, float w) { if (w <= 0) return; d.TryGetValue(k, out var x); d[k] = x + w; }

    // vertex positions in model (root) space, as skinned by the bind pose (= rest)
    public static Vector3[] BindSpace(SkinnedMeshRenderer smr, Mesh mesh)
    {
        var root = smr.transform.root;
        var m = root.worldToLocalMatrix * smr.transform.localToWorldMatrix;
        return mesh.vertices.Select(p => m.MultiplyPoint3x4(p)).ToArray();
    }

    // union-find over triangles, vertices welded by position
    public static int[] Islands(Mesh mesh, out int count)
    {
        var verts = mesh.vertices;
        var parent = Enumerable.Range(0, verts.Length).ToArray();
        int Find(int a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }
        void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
        var weld = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < verts.Length; i++)
        {
            var key = Vector3Int.RoundToInt(verts[i] * 100000f);
            if (weld.TryGetValue(key, out int j)) Union(i, j); else weld[key] = i;
        }
        var tris = mesh.triangles;
        for (int t = 0; t < tris.Length; t += 3) { Union(tris[t], tris[t + 1]); Union(tris[t + 1], tris[t + 2]); }
        var id = new Dictionary<int, int>();
        var outIds = new int[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            int r = Find(i);
            if (!id.TryGetValue(r, out int k)) { k = id.Count; id[r] = k; }
            outIds[i] = k;
        }
        count = id.Count;
        return outIds;
    }
}
#endif
