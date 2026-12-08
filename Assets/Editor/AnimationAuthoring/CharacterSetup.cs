#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

// Builds AnimatorControllers from the authored clips and wires them into the level scenes.
// The parameter names match what the gameplay scripts already set.
public static class CharacterSetup
{
    public class St
    {
        public string name, clip; public bool loop = true; public float speed = 1f;
        public St(string n, string c, float sp = 1f) { name = n; clip = c; speed = sp; }
    }

    static AnimationClip Clip(string path)
    {
        var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (c == null) throw new System.Exception("missing clip " + path);
        return c;
    }

    public static AnimatorController NewController(string path, params (string name, AnimatorControllerParameterType type)[] ps)
    {
        if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
        var ctl = AnimatorController.CreateAnimatorControllerAtPath(path);
        foreach (var p in ps) ctl.AddParameter(p.name, p.type);
        return ctl;
    }

    public static AnimatorState State(AnimatorController ctl, string name, string clipPath, float speed = 1f)
    {
        var sm = ctl.layers[0].stateMachine;
        var st = sm.AddState(name);
        st.motion = Clip(clipPath);
        st.speed = speed;
        return st;
    }

    public static AnimatorStateTransition T(AnimatorState from, AnimatorState to, float dur, float exitTime = -1f, params (AnimatorConditionMode m, float th, string p)[] conds)
    {
        var t = from.AddTransition(to);
        t.duration = dur; t.hasFixedDuration = true;
        t.hasExitTime = exitTime >= 0f; if (exitTime >= 0f) t.exitTime = exitTime;
        foreach (var c in conds) t.AddCondition(c.m, c.th, c.p);
        return t;
    }

    public static AnimatorStateTransition Any(AnimatorController ctl, AnimatorState to, float dur, params (AnimatorConditionMode m, float th, string p)[] conds)
    {
        var t = ctl.layers[0].stateMachine.AddAnyStateTransition(to);
        t.duration = dur; t.hasFixedDuration = true; t.canTransitionToSelf = false; t.hasExitTime = false;
        foreach (var c in conds) t.AddCondition(c.m, c.th, c.p);
        return t;
    }

    static Transform Find(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

    static Vector3 V(string s)
    {
        var p = s.Split(',');
        return new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture));
    }

    static AnimatorControllerParameterType B = AnimatorControllerParameterType.Bool, Tr = AnimatorControllerParameterType.Trigger, F = AnimatorControllerParameterType.Float;

    static Bounds RenderBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>(true).Where(r => r is SkinnedMeshRenderer || r is MeshRenderer).ToArray();
        var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b;
    }

    // ---------------- Hero (Voidwing Sentinel in every level) ----------------
    public static AnimatorController HeroController()
    {
        string dir = MoveLibrary.OutRoot + "/Hero3/";
        var ctl = NewController(dir + "Hero.controller", ("isWalking", B), ("isRunning", B), ("Attack", Tr), ("Die", Tr), ("Hit", Tr));
        var idle = State(ctl, "Idle", dir + "Hero3_Idle.anim");
        var walk = State(ctl, "Walk", dir + "Hero3_Run.anim", 0.26f);
        var run = State(ctl, "Run", dir + "Hero3_Run.anim", 0.42f);
        var atk = State(ctl, "Attack", dir + "Hero3_Attack.anim");
        var hit = State(ctl, "Hit", dir + "Hero3_Hit.anim");
        var die = State(ctl, "Die", dir + "Hero3_Death.anim");
        ctl.layers[0].stateMachine.defaultState = idle;
        T(idle, walk, 0.12f, -1, (AnimatorConditionMode.If, 0, "isWalking"));
        T(idle, run, 0.12f, -1, (AnimatorConditionMode.If, 0, "isRunning"));
        T(walk, run, 0.15f, -1, (AnimatorConditionMode.If, 0, "isRunning"));
        T(walk, idle, 0.15f, -1, (AnimatorConditionMode.IfNot, 0, "isWalking"), (AnimatorConditionMode.IfNot, 0, "isRunning"));
        T(run, walk, 0.15f, -1, (AnimatorConditionMode.IfNot, 0, "isRunning"), (AnimatorConditionMode.If, 0, "isWalking"));
        T(run, idle, 0.15f, -1, (AnimatorConditionMode.IfNot, 0, "isRunning"), (AnimatorConditionMode.IfNot, 0, "isWalking"));
        Any(ctl, atk, 0.06f, (AnimatorConditionMode.If, 0, "Attack"));
        T(atk, idle, 0.18f, 0.94f);
        T(atk, run, 0.15f, 0.9f, (AnimatorConditionMode.If, 0, "isRunning"));
        Any(ctl, hit, 0.05f, (AnimatorConditionMode.If, 0, "Hit"));
        T(hit, idle, 0.15f, 0.85f);
        Any(ctl, die, 0.08f, (AnimatorConditionMode.If, 0, "Die"));
        AssetDatabase.SaveAssets();
        return ctl;
    }

    // "Scene|HeroObjectName"
    public static string Hero(string arg)
    {
        var a = arg.Split('|');
        var ctl = AssetDatabase.LoadAssetAtPath<AnimatorController>(MoveLibrary.OutRoot + "/Hero3/Hero.controller") ?? HeroController();
        var scene = EditorSceneManager.OpenScene(a[0]);
        var hero = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).First(t => t.name.Trim() == a[1].Trim()).gameObject;
        Bounds old = RenderBounds(hero);
        if (PrefabUtility.IsPartOfPrefabInstance(hero)) PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(hero), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

        bool isSentinel = Find(hero.transform, "target_character") != null && hero.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(r => r.sharedMesh != null && r.bones.Length == 63);
        string info = "";
        if (!isSentinel)
        {
            foreach (Transform c in hero.transform.Cast<Transform>().ToList())
                if (c.name == "output_unwrapped" || c.name == "target_character" || c.name == "Icosphere") Object.DestroyImmediate(c.gameObject);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(MoveLibrary.Hero3Model));
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            foreach (Transform c in model.transform.Cast<Transform>().ToList()) c.SetParent(hero.transform, false);
            Object.DestroyImmediate(model);
            // same height as the old model, feet where its feet were
            Bounds nb = RenderBounds(hero);
            float k = old.size.y / Mathf.Max(0.01f, nb.size.y);
            hero.transform.localScale *= k;
            nb = RenderBounds(hero);
            float dy = old.min.y - nb.min.y;
            foreach (Transform c in hero.transform) if (c.name == "output_unwrapped" || c.name == "target_character") c.position += Vector3.up * dy;
            info = " swapped (scale x" + k.ToString("F2") + ", height " + old.size.y.ToString("F2") + ")";
        }
        var an = hero.GetComponent<Animator>();
        an.runtimeAnimatorController = ctl; an.avatar = null; an.applyRootMotion = false; an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        { var so = new SerializedObject(an); so.FindProperty("m_HasTransformHierarchy").boolValue = true; so.ApplyModifiedPropertiesWithoutUndo(); }   // the old model was "optimized"; the authored clips need real bones
        var smr = hero.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderByDescending(r => r.bones.Length).First();
        smr.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(MoveLibrary.OutRoot + "/Hero3/Hero3_Reskinned.asset");
        smr.updateWhenOffscreen = true;
        foreach (var pm in hero.GetComponents<ProceduralMotion>()) pm.enabled = false;
        foreach (var ds in hero.GetComponents<HeroDualSwords>()) ds.enabled = false;
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        return a[0] + " hero " + a[1] + info;
    }

    // ---------------- Lich (Level 1 boss) ----------------
    public static string Lich(string _)
    {
        string dir = MoveLibrary.OutRoot + "/Lich/";
        var ctl = NewController(dir + "Lich.controller", ("Speed", F), ("Skill1", Tr), ("Skill3", Tr), ("Die", Tr));
        var idle = State(ctl, "Idle", dir + "Lich_Idle.anim");
        var walk = State(ctl, "Walk", dir + "Lich_Run.anim", 0.28f);
        var s1 = State(ctl, "Skill1", dir + "Lich_Summon.anim");
        var s3 = State(ctl, "Skill3", dir + "Lich_Flame.anim");
        var die = State(ctl, "Die", dir + "Lich_Death.anim");
        ctl.layers[0].stateMachine.defaultState = idle;
        T(idle, walk, 0.2f, -1, (AnimatorConditionMode.Greater, 0.2f, "Speed"));
        T(walk, idle, 0.2f, -1, (AnimatorConditionMode.Less, 0.2f, "Speed"));
        Any(ctl, s1, 0.12f, (AnimatorConditionMode.If, 0, "Skill1")); T(s1, idle, 0.2f, 0.95f);
        Any(ctl, s3, 0.1f, (AnimatorConditionMode.If, 0, "Skill3")); T(s3, idle, 0.2f, 0.95f);
        Any(ctl, die, 0.08f, (AnimatorConditionMode.If, 0, "Die"));
        AssetDatabase.SaveAssets();

        var scene = EditorSceneManager.OpenScene("Assets/Level 1.unity");
        var boss = GameObject.Find("Boss 1");
        if (PrefabUtility.IsPartOfPrefabInstance(boss)) PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(boss), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        var an = boss.GetComponent<Animator>();
        an.runtimeAnimatorController = ctl; an.avatar = null; an.applyRootMotion = false; an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        var smr = boss.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderByDescending(r => r.bones.Length).First();
        smr.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(dir + "Lich_Reskinned.asset"); smr.updateWhenOffscreen = true;
        foreach (var pm in boss.GetComponents<ProceduralMotion>()) pm.enabled = false;
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        return "Lich wired, smr bones=" + smr.bones.Length;
    }

    // ---------------- Colossus (Level 3 boss) ----------------
    public static string Colossus(string _)
    {
        string dir = MoveLibrary.OutRoot + "/Colossus/";
        var ctl = NewController(dir + "Colossus.controller", ("Speed", F), ("RunSpeed", F), ("Punch", Tr), ("Jump", Tr), ("Throw", Tr), ("Die", Tr));
        var idle = State(ctl, "Idle", dir + "Colossus_Idle.anim");
        var run = State(ctl, "Run", dir + "Colossus_Run.anim", 0.42f);
        run.speedParameterActive = true; run.speedParameter = "RunSpeed";
        var punch = State(ctl, "Punch", dir + "Colossus_Punch.anim");
        var jump = State(ctl, "Jump", dir + "Colossus_Jump.anim");
        var thr = State(ctl, "Throw", dir + "Colossus_Throw.anim");
        var die = State(ctl, "Die", dir + "Colossus_Death.anim");
        ctl.layers[0].stateMachine.defaultState = idle;
        T(idle, run, 0.25f, -1, (AnimatorConditionMode.Greater, 0.4f, "Speed"));
        T(run, idle, 0.3f, -1, (AnimatorConditionMode.Less, 0.4f, "Speed"));
        Any(ctl, punch, 0.1f, (AnimatorConditionMode.If, 0, "Punch")); T(punch, idle, 0.25f, 0.95f);
        Any(ctl, jump, 0.1f, (AnimatorConditionMode.If, 0, "Jump")); T(jump, idle, 0.25f, 0.97f);
        Any(ctl, thr, 0.1f, (AnimatorConditionMode.If, 0, "Throw")); T(thr, idle, 0.25f, 0.96f);
        Any(ctl, die, 0.1f, (AnimatorConditionMode.If, 0, "Die"));
        AssetDatabase.SaveAssets();
        // RunSpeed default 1 x state speed 0.42; the script drives 0.5..1.3
        run.speed = 0.5f;

        var scene = EditorSceneManager.OpenScene("Assets/Level 3.unity");
        var boss = GameObject.Find("boss 3");
        var an = boss.GetComponentInChildren<Animator>();
        an.runtimeAnimatorController = ctl; an.applyRootMotion = false; an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        var cb = boss.GetComponent<ColossusBoss>();
        cb.authoredAnimation = true;
        cb.rightHand = Find(boss.transform, "RightHand"); cb.leftHand = Find(boss.transform, "LeftHand");
        EditorUtility.SetDirty(cb);
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        return "Colossus wired hands=" + (cb.rightHand != null) + "," + (cb.leftHand != null);
    }

    // ---------------- Huntress ----------------
    public static string Huntress(string _)
    {
        string dir = MoveLibrary.OutRoot + "/Huntress/";
        var ctl = NewController(dir + "Huntress.controller",
            ("isWalking", AnimatorControllerParameterType.Bool), ("Attack", AnimatorControllerParameterType.Trigger),
            ("Die", AnimatorControllerParameterType.Trigger), ("Hit", AnimatorControllerParameterType.Trigger));
        var idle = State(ctl, "Idle", dir + "Huntress_Idle.anim");
        var run = State(ctl, "Run", dir + "Huntress_Run.anim", 0.85f);
        var shoot = State(ctl, "Shoot", dir + "Huntress_Shoot.anim");
        var hit = State(ctl, "Hit", dir + "Huntress_Hit.anim");
        var die = State(ctl, "Die", dir + "Huntress_Death.anim");
        ctl.layers[0].stateMachine.defaultState = idle;
        T(idle, run, 0.15f, -1, (AnimatorConditionMode.If, 0, "isWalking"));
        T(run, idle, 0.2f, -1, (AnimatorConditionMode.IfNot, 0, "isWalking"));
        Any(ctl, shoot, 0.12f, (AnimatorConditionMode.If, 0, "Attack"));
        T(shoot, idle, 0.2f, 0.92f);
        T(shoot, run, 0.15f, 0.92f, (AnimatorConditionMode.If, 0, "isWalking"));
        Any(ctl, hit, 0.05f, (AnimatorConditionMode.If, 0, "Hit"));
        T(hit, idle, 0.15f, 0.85f);
        Any(ctl, die, 0.08f, (AnimatorConditionMode.If, 0, "Die"));
        AssetDatabase.SaveAssets();

        // scene
        EditorSceneManager.OpenScene("Assets/level2.unity");
        var boss = GameObject.Find("Archer_Boss");
        var an = boss.GetComponent<Animator>();
        an.runtimeAnimatorController = ctl;
        an.applyRootMotion = false;
        an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        var smr = boss.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderByDescending(r => r.bones.Length).First();
        smr.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(SkinFix.HuntressMesh);
        smr.updateWhenOffscreen = true;
        var ico = Find(boss.transform, "Icosphere"); if (ico) ico.gameObject.SetActive(false);
        var pm = boss.GetComponent<ProceduralMotion>(); if (pm) pm.enabled = false;
        var bow = boss.GetComponent<BowRig>(); if (bow == null) bow = boss.AddComponent<BowRig>();
        bow.bowHand = Find(boss.transform, "mixamorig:LeftHand");
        bow.stringHand = Find(boss.transform, "mixamorig:RightHand");
        var tips = File.ReadAllText("Temp/bowtips.txt").Split(';');
        bow.tipA = V(tips[0]); bow.tipB = V(tips[1]);
        EditorUtility.SetDirty(boss);
        EditorSceneManager.MarkSceneDirty(boss.scene);
        EditorSceneManager.SaveScene(boss.scene);
        return "Huntress wired: controller=" + AssetDatabase.GetAssetPath(ctl) + " tips=" + bow.tipA + " " + bow.tipB;
    }
}
#endif
