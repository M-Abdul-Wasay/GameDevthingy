#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using P = PoseBaker.Pose;
using K = PoseBaker.Key;
using E = PoseBaker.Ease;

// The hand-authored moves. Body space: x = right, y = up, z = forward (towards the target).
public static class MoveLibrary
{
    public const string OutRoot = "Assets/Animations/Authored";

    static string Saved(List<AnimationClip> clips, string folder)
    {
        var names = new List<string>();
        foreach (var c in clips) { PoseBaker.Save(c, folder); names.Add(c.name + " " + c.length.ToString("F2") + "s"); }
        AssetDatabase.SaveAssets();
        return folder + ": " + string.Join(", ", names);
    }

    static void Event(AnimationClip c, float t, string fn)
    {
        var ev = new List<AnimationEvent>(AnimationUtility.GetAnimationEvents(c)) { new AnimationEvent { time = t, functionName = fn } };
        AnimationUtility.SetAnimationEvents(c, ev.ToArray());
    }

    // ---------------- Huntress (Level 2 boss): a real draw, anchor and release ----------------
    // bow axis (lower tip -> upper tip) in the rest pose, body space
    static readonly Vector3 BowAxis = new Vector3(-1.173f, 0.678f, -0.522f);
    public const float HuntressRelease = 1.0f;

    static P HuntressStance()
    {
        // side-on to the target (left shoulder leads), weight settled, head turned back to the target
        return new P().Rot("Hips", 0, 68, 0).Rot("Spine", 0, 9, 0).Rot("Chest", -2, 9, 0)
            .Rot("Neck", 0, -38, 0).Rot("Head", 4, -42, 0).Hips(0, -0.05f, 0)
            .Reach("LLegIK", -0.04f, 0.16f, 0.24f, 0.94f, 0, 0.34f)
            .Reach("RLegIK", 0.06f, 0.16f, -0.22f, 0.94f, 0, 0.34f);
    }
    static P HReady() => HuntressStance()
        .Reach("L", 0.18f, 1.08f, 0.40f, -1, -0.6f, 0).Twist("LHand", BowAxis, new Vector3(0.1f, 0.75f, 0.65f))
        .Reach("R", 0.16f, 1.10f, 0.30f, 0.6f, -1, -0.3f);
    static P HNock() => HuntressStance()
        .Reach("L", 0.04f, 1.44f, 0.64f, -0.6f, -1, 0).Twist("LHand", BowAxis, new Vector3(0, 1, 0.08f))
        .Reach("R", 0.05f, 1.46f, 0.44f, 0.3f, -0.2f, -1);
    static P HDraw(float creep) => HuntressStance().Rot("Chest", -5, 11, 0)
        .Reach("L", 0.02f, 1.50f, 0.80f, -0.5f, -1, 0).Twist("LHand", BowAxis, new Vector3(0, 1, 0.05f))
        .Reach("R", 0.08f, 1.52f, 0.02f - creep, 0.2f, 0.45f, -1);
    static P HLoose() => HuntressStance().Rot("Chest", -6, 12, 0)
        .Reach("L", 0.03f, 1.48f, 0.83f, -0.5f, -1, 0).Twist("LHand", BowAxis, new Vector3(0, 1, 0.12f))
        .Reach("R", 0.13f, 1.56f, -0.16f, 0.2f, 0.6f, -1);

    public static string Huntress(string _)
    {
        var rig = PoseBaker.LoadRig(SkinFix.HuntressModel);
        try
        {
            var clips = new List<AnimationClip>();
            clips.Add(PoseBaker.Bake(rig, "Huntress_Idle", new List<K> {
                new K(0, HReady()),
                new K(1.3f, HReady().With(p => p.Hips(0, -0.07f, 0).Rot("Chest", 1, 9, 0).Reach("L", 0.18f, 1.07f, 0.41f, -1, -0.6f, 0))),
                new K(2.6f, HReady()) }, true));

            var shot = PoseBaker.Bake(rig, "Huntress_Shoot", new List<K> {
                new K(0, HReady()),
                new K(0.30f, HNock(), E.Smooth),
                new K(0.78f, HDraw(0), E.Out),
                new K(HuntressRelease - 0.02f, HDraw(0.015f), E.Linear),
                new K(HuntressRelease + 0.06f, HLoose(), E.Snap),
                new K(1.45f, HLoose().With(p => p.Reach("R", 0.14f, 1.55f, -0.18f, 0.2f, 0.6f, -1)), E.Out),
                new K(2.0f, HReady(), E.Smooth) }, false);
            Event(shot, 0.30f, "OnBowNock");
            Event(shot, HuntressRelease, "OnBowRelease");
            clips.Add(shot);

            clips.Add(PoseBaker.Bake(rig, "Huntress_Hit", new List<K> {
                new K(0, HReady()),
                new K(0.09f, HReady().With(p => p.Rot("Chest", -16, 0, 0).Rot("Head", -12, -42, 0).Hips(0, -0.09f, -0.07f)), E.Snap),
                new K(0.5f, HReady()) }, false));

            clips.Add(PoseBaker.Bake(rig, "Huntress_Death", new List<K> {
                new K(0, HReady()),
                new K(0.22f, HReady().With(p => p.Rot("Chest", -22, 0, 0).Rot("Head", -18, -30, 0).Hips(0, -0.06f, -0.1f)), E.Snap),
                new K(0.75f, new P().Rot("Hips", 25, 50, 0).Rot("Spine", 20, 0, 0).Rot("Head", 15, 0, 0).Hips(0, -0.48f, -0.08f)
                    .Reach("LLegIK", -0.12f, 0.16f, 0.25f, 0, 0, 1).Reach("RLegIK", 0.14f, 0.16f, -0.05f, 0, 0, 1)
                    .Aim("LArm", -0.4f, -1, 0.3f).Aim("LForeArm", -0.2f, -1, 0.5f).Aim("RArm", 0.4f, -1, 0.3f).Aim("RForeArm", 0.2f, -1, 0.5f), E.In),
                new K(1.25f, new P().Rot("Hips", -84, 40, 0).Rot("Spine", -6, 0, 0).Rot("Head", -10, 20, 0).Hips(0, -0.80f, -0.45f)
                    .Aim("LUpLeg", -0.15f, -0.25f, 1).Aim("LLeg", -0.1f, -0.1f, 1).Aim("RUpLeg", 0.2f, -0.2f, 1).Aim("RLeg", 0.1f, -0.15f, 1)
                    .Aim("LArm", -1, -0.2f, -0.3f).Aim("LForeArm", -1, -0.3f, 0.2f).Aim("RArm", 1, -0.2f, 0.1f).Aim("RForeArm", 0.8f, -0.3f, 0.6f), E.In),
                new K(1.6f, new P().Rot("Hips", -88, 40, 0).Rot("Spine", -2, 0, 0).Rot("Head", -4, 25, 0).Hips(0, -0.82f, -0.48f)
                    .Aim("LUpLeg", -0.15f, -0.2f, 1).Aim("LLeg", -0.1f, -0.1f, 1).Aim("RUpLeg", 0.2f, -0.18f, 1).Aim("RLeg", 0.1f, -0.12f, 1)
                    .Aim("LArm", -1, -0.25f, -0.3f).Aim("LForeArm", -1, -0.3f, 0.2f).Aim("RArm", 1, -0.25f, 0.1f).Aim("RForeArm", 0.8f, -0.35f, 0.6f), E.Out) }, false));

            var run = PoseBaker.Retarget(rig, "Assets/Boss 2/Meshy_AI_archer_biped_Animation_all_frame_rate_60.fbx", "Running", "Huntress_Run");
            clips.Add(run);
            return Saved(clips, OutRoot + "/Huntress");
        }
        finally { PoseBaker.Release(rig); }
    }

    const float N = float.NaN;   // foot target height: keep rest height
    static P Feet(P p, float lx, float lz, float rx, float rz, float poleZ = 1f)
        => p.Reach("LLegIK", lx, N, lz, 0.2f, 0, poleZ).Reach("RLegIK", rx, N, rz, -0.2f, 0, poleZ);

    // ---------------- Hero form 2 (sword in the right hand) ----------------
    public const string Hero2Model = "Assets/Main Character form 2/Meshy_AI_Toxic_Direwolf_biped_Animation_all_frame_rate_60.fbx";
    public const string Hero3Model = "Assets/Main Character form 3/Meshy_AI_Voidwing_Sentinel_biped_Animation_all_frame_rate_60.fbx";
    static readonly Vector3 BladeR = new Vector3(0.8f, -0.55f, 0.2f);   // right sword, rest pose, body space
    static readonly Vector3 BladeL = new Vector3(-0.8f, -0.55f, 0.2f);

    static P H2Guard() => Feet(new P().Rot("Hips", 0, -18, 0).Rot("Spine", 6, 10, 0).Rot("Chest", 4, 6, 0).Rot("Head", -6, 0, 0).Hips(0, -0.07f, 0), -0.17f, -0.06f, 0.15f, 0.16f)
        .Reach("R", 0.24f, 1.02f, 0.34f, 1, -0.6f, -0.4f).Twist("RHand", BladeR, new Vector3(0.15f, 0.9f, 0.7f))
        .Reach("L", -0.2f, 1.08f, 0.28f, -1, -0.6f, 0);

    public static string Hero2(string _) => Hero(Hero2Model, "Hero2", false);
    public static string Hero3(string _) => Hero(Hero3Model, "Hero3", true);

    static string Hero(string model, string name, bool dual)
    {
        var rig = PoseBaker.LoadRig(model);
        try
        {
            var clips = new List<AnimationClip>();
            System.Func<P, P> L = p => dual ? p : p;   // placeholder for symmetry tweaks
            P guard = dual
                ? Feet(new P().Rot("Spine", 8, 0, 0).Rot("Chest", 4, 0, 0).Rot("Head", -8, 0, 0).Hips(0, -0.08f, 0), -0.2f, 0.02f, 0.2f, 0.12f)
                    .Reach("R", 0.3f, 1.0f, 0.3f, 1, -0.6f, -0.3f).Twist("RHand", BladeR, new Vector3(0.3f, 0.8f, 0.6f))
                    .Reach("L", -0.3f, 1.05f, 0.24f, -1, -0.6f, -0.3f).Twist("LHand", BladeL, new Vector3(-0.3f, 0.8f, 0.6f))
                : H2Guard();

            clips.Add(PoseBaker.Bake(rig, name + "_Idle", new List<K> {
                new K(0, guard),
                new K(1.1f, guard.With(p => p.Hips(0, -0.1f, 0).Rot("Chest", 7, dual ? 0 : 6, 0))),
                new K(2.2f, guard) }, true));

            // two-strike combo: impacts at 20% and 70% of the clip (HeroAttack.hitPoints)
            const float len = 1.25f, hit1 = 0.25f, hit2 = 0.875f;
            P wind1 = Feet(new P().Rot("Hips", 0, 10, 0).Rot("Spine", 4, 22, 0).Rot("Chest", 0, 18, 0).Hips(0, -0.05f, 0), -0.17f, -0.04f, 0.15f, 0.12f)
                .Reach("R", 0.42f, 1.62f, -0.08f, 1, 0.2f, -0.6f).Twist("RHand", BladeR, new Vector3(0.1f, 1, -0.4f))
                .Reach("L", dual ? -0.42f : -0.12f, dual ? 1.55f : 1.15f, dual ? -0.05f : 0.38f, -1, 0.2f, -0.4f);
            if (dual) wind1.Twist("LHand", BladeL, new Vector3(-0.1f, 1, -0.4f));
            P strike1 = Feet(new P().Rot("Hips", 0, -22, 0).Rot("Spine", 14, -20, 0).Rot("Chest", 6, -16, 0).Rot("Head", -10, 14, 0).Hips(0, -0.16f, 0.1f), -0.2f, -0.08f, 0.12f, 0.42f)
                .Reach("R", -0.3f, 0.78f, 0.5f, 1, -1, 0).Twist("RHand", BladeR, new Vector3(-1, -0.4f, 0.5f))
                .Reach("L", dual ? 0.3f : -0.32f, dual ? 0.78f : 1.0f, dual ? 0.5f : 0.1f, -1, -1, 0);
            if (dual) strike1.Twist("LHand", BladeL, new Vector3(1, -0.4f, 0.5f));
            P follow1 = strike1.With(p => p.Reach("R", -0.42f, 0.66f, 0.3f, 1, -1, 0).Rot("Spine", 16, -26, 0).Hips(0, -0.18f, 0.1f));
            if (dual) follow1.Reach("L", 0.42f, 0.66f, 0.3f, -1, -1, 0);
            P wind2 = strike1.With(p => p.Reach("R", -0.38f, 0.72f, 0.38f, 1, -1, -0.2f).Rot("Spine", 10, -32, 0).Rot("Chest", 4, -20, 0).Hips(0, -0.2f, 0.08f));
            P strike2 = Feet(new P().Rot("Hips", 0, 18, 0).Rot("Spine", -4, 26, 0).Rot("Chest", -6, 16, 0).Rot("Head", -4, -12, 0).Hips(0, -0.02f, 0.18f), -0.16f, 0.1f, 0.16f, 0.5f)
                .Reach("R", 0.46f, 1.6f, 0.42f, 1, -0.4f, -0.3f).Twist("RHand", BladeR, new Vector3(0.4f, 1, 0.5f))
                .Reach("L", dual ? -0.46f : -0.3f, dual ? 1.6f : 1.05f, dual ? 0.42f : 0.05f, -1, -0.4f, -0.3f);
            if (dual) strike2.Twist("LHand", BladeL, new Vector3(-0.4f, 1, 0.5f));
            P follow2 = strike2.With(p => p.Reach("R", 0.5f, 1.66f, 0.1f, 1, 0, -0.5f).Rot("Chest", -8, 22, 0));
            if (dual) follow2.Reach("L", -0.5f, 1.66f, 0.1f, -1, 0, -0.5f);
            clips.Add(PoseBaker.Bake(rig, name + "_Attack", new List<K> {
                new K(0, guard),
                new K(hit1 - 0.13f, wind1, E.Out),
                new K(hit1, strike1, E.In),
                new K(hit1 + 0.16f, follow1, E.Out),
                new K(hit2 - 0.16f, wind2, E.Smooth),
                new K(hit2, strike2, E.In),
                new K(hit2 + 0.15f, follow2, E.Out),
                new K(len, guard, E.Smooth) }, false));

            clips.Add(PoseBaker.Bake(rig, name + "_Hit", new List<K> {
                new K(0, guard),
                new K(0.08f, guard.With(p => p.Rot("Spine", -14, 0, 0).Rot("Head", -16, 0, 0).Hips(0, -0.1f, -0.08f)), E.Snap),
                new K(0.45f, guard) }, false));

            clips.Add(PoseBaker.Bake(rig, name + "_Death", new List<K> {
                new K(0, guard),
                new K(0.25f, guard.With(p => p.Rot("Spine", -18, 0, 0).Rot("Head", -20, 0, 0).Hips(0, -0.08f, -0.08f)), E.Snap),
                new K(0.7f, new P().Rot("Hips", 20, 0, 0).Rot("Spine", 25, 0, 0).Rot("Head", 15, 0, 0).Hips(0, -0.5f, 0.05f)
                    .Reach("LLegIK", -0.15f, N, 0.25f, 0, 0, 1).Reach("RLegIK", 0.15f, N, 0.1f, 0, 0, 1)
                    .Aim("LArm", -0.3f, -1, 0.3f).Aim("LForeArm", -0.2f, -1, 0.5f).Aim("RArm", 0.3f, -1, 0.3f).Aim("RForeArm", 0.2f, -1, 0.5f), E.In),
                new K(1.15f, new P().Rot("Hips", 86, 0, 0).Rot("Spine", 4, 0, 0).Rot("Head", 6, 15, 0).Hips(0, -0.78f, 0.5f)
                    .Aim("LUpLeg", -0.12f, -0.25f, -1).Aim("LLeg", -0.1f, -0.1f, -1).Aim("RUpLeg", 0.15f, -0.2f, -1).Aim("RLeg", 0.1f, -0.15f, -1)
                    .Aim("LArm", -1, -0.3f, 0.3f).Aim("LForeArm", -1, -0.3f, 0.6f).Aim("RArm", 1, -0.3f, 0.2f).Aim("RForeArm", 0.8f, -0.3f, 0.7f), E.In),
                new K(1.45f, new P().Rot("Hips", 88, 0, 0).Rot("Spine", 1, 0, 0).Rot("Head", 3, 18, 0).Hips(0, -0.8f, 0.52f)
                    .Aim("LUpLeg", -0.12f, -0.22f, -1).Aim("LLeg", -0.1f, -0.1f, -1).Aim("RUpLeg", 0.15f, -0.18f, -1).Aim("RLeg", 0.1f, -0.12f, -1)
                    .Aim("LArm", -1, -0.35f, 0.3f).Aim("LForeArm", -1, -0.35f, 0.6f).Aim("RArm", 1, -0.35f, 0.2f).Aim("RForeArm", 0.8f, -0.35f, 0.7f), E.Out) }, false));

            clips.Add(PoseBaker.Retarget(rig, model, "Running", name + "_Run"));
            return Saved(clips, OutRoot + "/" + name);
        }
        finally { PoseBaker.Release(rig); }
    }

    // ---------------- Voidforge Colossus (Level 3 boss): heavy boxer ----------------
    public const string ColossusModel = "Assets/Boss 3/Meshy_AI_Voidforge_Colossus_biped_Animation_all_frame_rate_60.fbx";
    public const float PunchHit1 = 0.45f, PunchHit2 = 1.05f, JumpLand = 1.6f, ThrowStart = 0.8f, ThrowGap = 0.25f;

    static P CGuard() => Feet(new P().Rot("Spine", 10, 0, 0).Rot("Chest", 6, 0, 0).Rot("Head", -10, 0, 0).Hips(0, -0.08f, 0), -0.26f, 0.06f, 0.26f, -0.08f)
        .Reach("R", 0.3f, 1.15f, 0.36f, 1, -1, -0.3f).Reach("L", -0.3f, 1.18f, 0.3f, -1, -1, -0.3f);

    public static string Colossus(string _)
    {
        var rig = PoseBaker.LoadRig(ColossusModel);
        try
        {
            var clips = new List<AnimationClip>();
            var g = CGuard();
            clips.Add(PoseBaker.Bake(rig, "Colossus_Idle", new List<K> {
                new K(0, g), new K(1.3f, g.With(p => p.Hips(0, -0.11f, 0).Rot("Chest", 9, 0, 0).Reach("R", 0.3f, 1.12f, 0.37f, 1, -1, -0.3f))), new K(2.6f, g) }, true));

            // right hook, then left uppercut
            var punch = PoseBaker.Bake(rig, "Colossus_Punch", new List<K> {
                new K(0, g),
                new K(PunchHit1 - 0.2f, Feet(g.Clone().Rot("Hips", 0, 18, 0).Rot("Spine", 12, 20, 0).Rot("Chest", 6, 12, 0).Hips(0, -0.1f, -0.06f), -0.26f, 0.06f, 0.26f, -0.1f)
                    .Reach("R", 0.5f, 1.2f, -0.12f, 1, 0.2f, -0.5f), E.Out),
                new K(PunchHit1, Feet(g.Clone().Rot("Hips", 0, -22, 0).Rot("Spine", 14, -24, 0).Rot("Chest", 6, -16, 0).Rot("Head", -10, 18, 0).Hips(0, -0.14f, 0.16f), -0.22f, 0.36f, 0.26f, -0.1f)
                    .Reach("R", -0.05f, 1.32f, 0.82f, 1, 0.6f, -0.2f), E.In),
                new K(PunchHit1 + 0.14f, Feet(g.Clone().Rot("Hips", 0, -26, 0).Rot("Spine", 14, -28, 0).Rot("Chest", 6, -18, 0).Hips(0, -0.15f, 0.17f), -0.22f, 0.36f, 0.26f, -0.1f)
                    .Reach("R", -0.22f, 1.28f, 0.66f, 1, 0.6f, -0.2f), E.Out),
                new K(PunchHit2 - 0.2f, Feet(g.Clone().Rot("Hips", 0, -18, 0).Rot("Spine", 20, -18, 0).Rot("Chest", 8, -8, 0).Hips(0, -0.28f, 0.1f), -0.22f, 0.32f, 0.26f, -0.1f)
                    .Reach("L", -0.18f, 0.82f, 0.28f, -1, -1, 0).Reach("R", 0.32f, 1.2f, 0.3f, 1, -1, -0.3f), E.Smooth),
                new K(PunchHit2, Feet(g.Clone().Rot("Hips", 0, 22, 0).Rot("Spine", -8, 24, 0).Rot("Chest", -6, 12, 0).Rot("Head", -18, -10, 0).Hips(0, 0.03f, 0.2f), -0.2f, 0.36f, 0.28f, 0.02f)
                    .Reach("L", 0.02f, 1.78f, 0.56f, -0.6f, -1, 0).Reach("R", 0.34f, 1.2f, 0.22f, 1, -1, -0.3f), E.In),
                new K(PunchHit2 + 0.16f, Feet(g.Clone().Rot("Hips", 0, 24, 0).Rot("Spine", -10, 26, 0).Rot("Chest", -6, 12, 0).Hips(0, 0.04f, 0.2f), -0.2f, 0.36f, 0.28f, 0.02f)
                    .Reach("L", 0.04f, 1.88f, 0.4f, -0.6f, -1, 0).Reach("R", 0.34f, 1.2f, 0.22f, 1, -1, -0.3f), E.Out),
                new K(1.75f, g, E.Smooth) }, false);
            clips.Add(punch);

            // jump slam: crouch, launch, fly with fists overhead, double-fist ground pound on landing
            var crouch = Feet(new P().Rot("Spine", 32, 0, 0).Rot("Chest", 10, 0, 0).Rot("Head", -25, 0, 0).Hips(0, -0.38f, -0.05f), -0.28f, 0.1f, 0.28f, 0.0f)
                .Reach("R", 0.38f, 0.75f, -0.3f, 1, 0, 1).Reach("L", -0.38f, 0.75f, -0.3f, -1, 0, 1);
            var launch = Feet(new P().Rot("Spine", -8, 0, 0).Rot("Head", -5, 0, 0).Hips(0, 0.02f, 0.05f), -0.18f, 0.05f, 0.18f, -0.1f)
                .Reach("R", 0.3f, 2.05f, 0.25f, 1, 0, -0.2f).Reach("L", -0.3f, 2.05f, 0.25f, -1, 0, -0.2f);
            var air = new P().Rot("Spine", -14, 0, 0).Rot("Head", 0, 0, 0).Hips(0, 0f, 0)
                .Aim("LUpLeg", -0.1f, -0.6f, 0.8f).Aim("LLeg", -0.05f, -1, -0.3f).Aim("RUpLeg", 0.1f, -0.9f, 0.3f).Aim("RLeg", 0.05f, -1, -0.5f)
                .Reach("R", 0.08f, 2.1f, -0.05f, 1, 0.3f, 0).Reach("L", -0.08f, 2.1f, -0.05f, -1, 0.3f, 0);
            var smash = Feet(new P().Rot("Spine", 46, 0, 0).Rot("Chest", 14, 0, 0).Rot("Head", -30, 0, 0).Hips(0, -0.5f, 0.05f), -0.32f, 0.15f, 0.32f, -0.05f)
                .Reach("R", 0.14f, 0.12f, 0.72f, 1, 1, 0).Reach("L", -0.14f, 0.12f, 0.72f, -1, 1, 0);
            var jump = PoseBaker.Bake(rig, "Colossus_Jump", new List<K> {
                new K(0, g), new K(0.55f, crouch, E.Out), new K(0.72f, launch, E.Snap), new K(1.05f, air, E.Out),
                new K(JumpLand - 0.14f, air.With(p => p.Reach("R", 0.1f, 2.05f, -0.25f, 1, 0.3f, 0).Reach("L", -0.1f, 2.05f, -0.25f, -1, 0.3f, 0).Rot("Spine", -20, 0, 0)), E.Smooth),
                new K(JumpLand, smash, E.In), new K(2.0f, smash.With(p => p.Hips(0, -0.46f, 0.05f)), E.Out), new K(2.45f, g, E.Smooth) }, false);
            clips.Add(jump);

            // lava barrage: gather overhead, then hurl with alternating arms
            var gather = Feet(new P().Rot("Spine", -14, 0, 0).Rot("Chest", -8, 0, 0).Rot("Head", 12, 0, 0).Hips(0, 0f, -0.05f), -0.26f, 0.06f, 0.26f, -0.08f)
                .Reach("R", 0.2f, 2.0f, 0.05f, 1, 0, 0).Reach("L", -0.2f, 2.0f, 0.05f, -1, 0, 0);
            var tk = new List<K> { new K(0, g), new K(ThrowStart - 0.05f, gather, E.Out) };
            for (int i = 0; i < 5; i++)
            {
                bool right = i % 2 == 0; float t = ThrowStart + i * ThrowGap;
                var hurl = Feet(new P().Rot("Spine", 18, right ? -20 : 20, 0).Rot("Chest", 6, right ? -10 : 10, 0).Rot("Head", -12, 0, 0).Hips(0, -0.12f, 0.12f), -0.26f, 0.2f, 0.26f, -0.08f);
                if (right) hurl.Reach("R", 0.05f, 1.45f, 0.85f, 1, 0.2f, 0).Reach("L", -0.32f, 1.85f, -0.15f, -1, 0, 0);
                else hurl.Reach("L", -0.05f, 1.45f, 0.85f, -1, 0.2f, 0).Reach("R", 0.32f, 1.85f, -0.15f, 1, 0, 0);
                tk.Add(new K(t + 0.06f, hurl, E.Snap));
            }
            tk.Add(new K(ThrowStart + 4 * ThrowGap + 0.5f, g, E.Smooth));
            clips.Add(PoseBaker.Bake(rig, "Colossus_Throw", tk, false));

            clips.Add(PoseBaker.Bake(rig, "Colossus_Death", new List<K> {
                new K(0, g),
                new K(0.3f, g.With(p => p.Rot("Spine", -16, 10, 0).Rot("Head", -24, 0, 0).Hips(0, -0.04f, -0.12f).Reach("R", 0.45f, 1.4f, 0.1f, 1, 0, 0).Reach("L", -0.45f, 1.4f, 0.1f, -1, 0, 0)), E.Snap),
                new K(0.95f, new P().Rot("Spine", 22, 0, 0).Rot("Head", 15, 0, 0).Hips(0, -0.62f, 0.05f)
                    .Aim("LUpLeg", -0.1f, -0.1f, 1).Aim("LLeg", -0.05f, -1, 0).Aim("RUpLeg", 0.1f, -0.1f, 1).Aim("RLeg", 0.05f, -1, 0)
                    .Reach("R", 0.35f, 0.55f, 0.35f, 1, 0, 0).Reach("L", -0.35f, 0.55f, 0.35f, -1, 0, 0), E.In),
                new K(1.2f, new P().Rot("Spine", 26, 0, 0).Rot("Head", 18, 0, 0).Hips(0, -0.6f, 0.06f)
                    .Aim("LUpLeg", -0.1f, -0.1f, 1).Aim("LLeg", -0.05f, -1, 0).Aim("RUpLeg", 0.1f, -0.1f, 1).Aim("RLeg", 0.05f, -1, 0)
                    .Reach("R", 0.35f, 0.5f, 0.38f, 1, 0, 0).Reach("L", -0.35f, 0.5f, 0.38f, -1, 0, 0), E.Out),
                new K(1.75f, new P().Rot("Hips", 82, 0, 0).Rot("Spine", 4, 0, 0).Rot("Head", 4, -20, 0).Hips(0, -0.82f, 0.62f)
                    .Aim("LUpLeg", -0.12f, -0.25f, -1).Aim("LLeg", -0.1f, -0.1f, -1).Aim("RUpLeg", 0.15f, -0.2f, -1).Aim("RLeg", 0.1f, -0.15f, -1)
                    .Aim("LArm", -1, -0.3f, 0.5f).Aim("LForeArm", -0.6f, -0.3f, 1).Aim("RArm", 1, -0.3f, 0.4f).Aim("RForeArm", 0.7f, -0.3f, 1), E.In),
                new K(2.1f, new P().Rot("Hips", 86, 0, 0).Rot("Spine", 1, 0, 0).Rot("Head", 2, -22, 0).Hips(0, -0.84f, 0.64f)
                    .Aim("LUpLeg", -0.12f, -0.22f, -1).Aim("LLeg", -0.1f, -0.1f, -1).Aim("RUpLeg", 0.15f, -0.18f, -1).Aim("RLeg", 0.1f, -0.12f, -1)
                    .Aim("LArm", -1, -0.35f, 0.5f).Aim("LForeArm", -0.6f, -0.35f, 1).Aim("RArm", 1, -0.35f, 0.4f).Aim("RForeArm", 0.7f, -0.35f, 1), E.Out) }, false));

            clips.Add(PoseBaker.Retarget(rig, ColossusModel, "Running", "Colossus_Run"));
            return Saved(clips, OutRoot + "/Colossus");
        }
        finally { PoseBaker.Release(rig); }
    }

    // ---------------- Frostflame Lich (Level 1 boss): caster ----------------
    public const string LichModel = "Assets/Boss 1/Meshy_AI_Frostflame_Lich_biped_Animation_all_frame_rate_60.fbx";
    static P LIdle() => Feet(new P().Rot("Spine", 12, 0, 0).Rot("Chest", 6, 0, 0).Rot("Head", -14, 0, 0).Hips(0, -0.06f, 0), -0.2f, 0.04f, 0.2f, -0.04f)
        .Reach("R", 0.36f, 1.0f, 0.22f, 1, -0.3f, -0.5f).Reach("L", -0.36f, 1.0f, 0.22f, -1, -0.3f, -0.5f);

    public static string Lich(string _)
    {
        var rig = PoseBaker.LoadRig(LichModel);
        try
        {
            var clips = new List<AnimationClip>();
            var g = LIdle();
            clips.Add(PoseBaker.Bake(rig, "Lich_Idle", new List<K> {
                new K(0, g), new K(1.4f, g.With(p => p.Hips(0, -0.09f, 0).Rot("Chest", 9, 0, 0).Reach("R", 0.38f, 1.04f, 0.25f, 1, -0.3f, -0.5f).Reach("L", -0.38f, 1.04f, 0.25f, -1, -0.3f, -0.5f))), new K(2.8f, g) }, true));

            // summon (2.5 s, minions rise at 0.8 s): claws rise, then rake down to the ground
            var raise = Feet(new P().Rot("Spine", -12, 0, 0).Rot("Chest", -8, 0, 0).Rot("Head", 14, 0, 0).Hips(0, 0f, -0.04f), -0.24f, 0.04f, 0.24f, -0.04f)
                .Reach("R", 0.42f, 1.6f, 0.2f, 1, -0.5f, -0.3f).Reach("L", -0.42f, 1.6f, 0.2f, -1, -0.5f, -0.3f);
            var rake = Feet(new P().Rot("Spine", 34, 0, 0).Rot("Chest", 10, 0, 0).Rot("Head", -20, 0, 0).Hips(0, -0.3f, 0.06f), -0.26f, 0.1f, 0.26f, -0.06f)
                .Reach("R", 0.36f, 0.3f, 0.5f, 1, 0.5f, 0).Reach("L", -0.36f, 0.3f, 0.5f, -1, 0.5f, 0);
            clips.Add(PoseBaker.Bake(rig, "Lich_Summon", new List<K> {
                new K(0, g), new K(0.62f, raise, E.Out), new K(0.8f, rake, E.In), new K(1.5f, rake.With(p => p.Hips(0, -0.27f, 0.06f)), E.Out), new K(2.5f, g, E.Smooth) }, false));

            // flame (2 s, fire leaves at 0.6 s): hands drawn back to the chest, then thrust forward
            var draw = Feet(new P().Rot("Spine", -4, 15, 0).Rot("Chest", -4, 10, 0).Hips(0, -0.04f, -0.06f), -0.22f, 0.04f, 0.22f, -0.1f)
                .Reach("R", 0.22f, 1.2f, 0.02f, 1, -0.5f, -0.5f).Reach("L", -0.16f, 1.22f, 0.04f, -1, -0.5f, -0.5f);
            var thrust = Feet(new P().Rot("Spine", 16, -6, 0).Rot("Chest", 6, -4, 0).Rot("Head", -12, 0, 0).Hips(0, -0.12f, 0.14f), -0.22f, 0.3f, 0.22f, -0.12f)
                .Reach("R", 0.12f, 1.25f, 0.68f, 1, -0.3f, 0).Reach("L", -0.12f, 1.25f, 0.68f, -1, -0.3f, 0);
            clips.Add(PoseBaker.Bake(rig, "Lich_Flame", new List<K> {
                new K(0, g), new K(0.45f, draw, E.Out), new K(0.6f, thrust, E.Snap), new K(1.3f, thrust.With(p => p.Reach("R", 0.13f, 1.24f, 0.65f, 1, -0.3f, 0)), E.Linear), new K(2.0f, g, E.Smooth) }, false));

            clips.Add(PoseBaker.Bake(rig, "Lich_Death", new List<K> {
                new K(0, g),
                new K(0.3f, g.With(p => p.Rot("Spine", -20, 0, 0).Rot("Head", 25, 0, 0).Reach("R", 0.45f, 1.45f, 0.1f, 1, 0, 0).Reach("L", -0.45f, 1.45f, 0.1f, -1, 0, 0)), E.Snap),
                new K(0.9f, new P().Rot("Spine", 30, 0, 0).Rot("Head", 20, 0, 0).Hips(0, -0.6f, 0.05f)
                    .Aim("LUpLeg", -0.1f, -0.1f, 1).Aim("LLeg", -0.05f, -1, 0).Aim("RUpLeg", 0.1f, -0.1f, 1).Aim("RLeg", 0.05f, -1, 0)
                    .Aim("LArm", -0.3f, -1, 0.2f).Aim("LForeArm", -0.2f, -1, 0.3f).Aim("RArm", 0.3f, -1, 0.2f).Aim("RForeArm", 0.2f, -1, 0.3f), E.In),
                new K(1.5f, new P().Rot("Hips", 84, 0, 0).Rot("Spine", 3, 0, 0).Rot("Head", 4, 20, 0).Hips(0, -0.8f, 0.6f)
                    .Aim("LUpLeg", -0.12f, -0.25f, -1).Aim("LLeg", -0.1f, -0.1f, -1).Aim("RUpLeg", 0.15f, -0.2f, -1).Aim("RLeg", 0.1f, -0.15f, -1)
                    .Aim("LArm", -1, -0.3f, 0.5f).Aim("LForeArm", -0.6f, -0.3f, 1).Aim("RArm", 1, -0.3f, 0.4f).Aim("RForeArm", 0.7f, -0.3f, 1), E.In) }, false));

            clips.Add(PoseBaker.Retarget(rig, Hero3Model, "Running", "Lich_Run"));
            return Saved(clips, OutRoot + "/Lich");
        }
        finally { PoseBaker.Release(rig); }
    }

    public static string Test(string modelPath)
    {
        var rig = PoseBaker.LoadRig(modelPath);
        try
        {
            var rest = new P();
            var forward = new P().Aim("LArm", 0, 0, 1).Aim("LForeArm", 0, 0, 1).Aim("RArm", 0, 0, 1).Aim("RForeArm", 0, 0, 1);
            var up = new P().Aim("LArm", -0.3f, 1, 0).Aim("LForeArm", -0.3f, 1, 0).Aim("RArm", 0.3f, 1, 0).Aim("RForeArm", 0.3f, 1, 0).Hips(0, -0.2f, 0);
            var clip = PoseBaker.Bake(rig, "Test", new List<K> { new K(0, rest), new K(0.5f, forward), new K(1f, up), new K(1.5f, rest) }, false);
            PoseBaker.Save(clip, OutRoot + "/_Test");
            AssetDatabase.SaveAssets();
            return OutRoot + "/_Test/Test.anim height=" + rig.height.ToString("F2") + " parts=" + string.Join(",", rig.part.Keys);
        }
        finally { PoseBaker.Release(rig); }
    }
}
#endif
