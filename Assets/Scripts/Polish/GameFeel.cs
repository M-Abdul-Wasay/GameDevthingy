using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// GAME FEEL (polish pass) - makes every scene feel and look better. NOTHING TO SET UP:
// it creates itself when the game starts and survives scene loads.
//
//   - hit-stop (a tiny freeze when a hit lands), slow motion, camera shake
//   - floating damage numbers, hurt flash, low-health heartbeat vignette
//   - post-processing (bloom, colour grading, vignette, anti-aliasing)
//   - fade in / fade out between scenes
//   - letterbox title card + camera focus when a boss is first seen
//   - "VANQUISHED" banner when a boss dies, then on to the next level
//   - pause menu on Esc
//
// Other scripts only call the static helpers, e.g. GameFeel.Hit(...), GameFeel.Shake(0.3f).
[DefaultExecutionOrder(-10000)]
public class GameFeel : MonoBehaviour
{
    // ================================================================ singleton

    static GameFeel inst;
    static bool quitting;

    public static GameFeel I
    {
        get
        {
            if (inst == null && !quitting && Application.isPlaying)
            {
                var go = new GameObject("[GameFeel]");
                DontDestroyOnLoad(go);
                inst = go.AddComponent<GameFeel>();
                go.AddComponent<GameFeelLate>();
            }
            return inst;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot() { var _ = I; }

    public static bool Paused { get; private set; }

    // ================================================================ settings

    [Header("Hit feel")]
    public float hitStop = 0.045f;
    public float killHitStop = 0.09f;
    public float hitShake = 0.16f;
    public float killShake = 0.32f;

    [Header("Look")]
    public Color sparkColor = new Color(0.55f, 0.9f, 1f);
    public Color hurtColor = new Color(0.85f, 0.05f, 0.08f);
    public Color goldColor = new Color(1f, 0.82f, 0.38f);

    [Header("Boss intro")]
    public float introDistance = 24f;

    // ================================================================ state

    float baseFixedDelta = 0.02f;
    bool controllingTime;
    float hitStopUntil;
    float slowStart, slowUntil, slowScale = 1f;

    float trauma;
    Transform shakenCam;
    Vector3 appliedPos;
    Quaternion appliedRot = Quaternion.identity;

    float flashAlpha, flashDecay = 3f;
    Color flashColor = Color.white;
    float hurtAlpha;

    float fadeAlpha = 1f, fadeTarget;
    bool sceneLoading;

    // title card
    string cardMain, cardSub;
    Color cardColor = Color.white;
    float cardStart, cardLen;
    bool cardBars;
    float bars;   // 0..1 letterbox amount

    // cinematic camera focus (read by CameraFollow)
    Transform focusT;
    float focusUntil, focusLen;

    // damage numbers
    class Popup { public Vector3 pos; public string text; public Color color; public float born; public float size; public Vector2 drift; }
    readonly List<Popup> popups = new List<Popup>();

    // bosses
    class Boss { public Transform t; public string name; public bool introduced, dead; }
    readonly List<Boss> bosses = new List<Boss>();
    bool flowStarted;

    // hero
    ShadowHeroController hero;
    HealthSystem heroHealthSys;
    float lastHeroFrac = -1f;
    float nextHeroSearch;

    // post fx
    Volume volume;
    ChromaticAberration chroma;
    Vignette vignette;
    ColorAdjustments colorAdj;
    float chromaKick;

    // gui
    Texture2D vignetteTex, softDot;
    GUIStyle popupStyle, cardStyle, cardSubStyle, menuTitleStyle, buttonStyle, hintStyle;
    Material particleMat;

    // ================================================================ lifecycle

    void Awake()
    {
        if (inst != null && inst != this) { Destroy(gameObject); return; }
        inst = this;
        baseFixedDelta = Time.fixedDeltaTime;
        Application.quitting += () => quitting = true;
        SceneManager.sceneLoaded += OnSceneLoaded;
        BuildTextures();
        OnSceneReady();
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (inst == this) { Time.timeScale = 1f; Time.fixedDeltaTime = baseFixedDelta; }
    }

    void OnSceneLoaded(Scene s, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        OnSceneReady();
    }

    void OnSceneReady()
    {
        Paused = false;
        Time.timeScale = 1f;
        Time.fixedDeltaTime = baseFixedDelta;
        controllingTime = false;
        hitStopUntil = slowUntil = 0f;
        trauma = 0f;
        shakenCam = null;
        appliedPos = Vector3.zero;
        appliedRot = Quaternion.identity;
        popups.Clear();
        bosses.Clear();
        flowStarted = false;
        sceneLoading = false;
        cardMain = null;
        bars = 0f;
        focusT = null;
        hero = null;
        heroHealthSys = null;
        lastHeroFrac = -1f;
        nextHeroSearch = 0f;
        flashAlpha = hurtAlpha = 0f;

        fadeAlpha = 1f;          // every scene fades in from black
        fadeTarget = 0f;

        SetupPostFx();
    }

    // ================================================================ public API

    /// Call when anything gets hit. point = where to put the sparks/number.
    public static void Hit(Transform target, Vector3 point, float amount, bool kill, bool boss = false)
    {
        var g = I; if (g == null) return;

        HitStop(kill ? g.killHitStop : g.hitStop);
        Shake(kill ? g.killShake : g.hitShake);
        g.chromaKick = Mathf.Max(g.chromaKick, kill ? 0.5f : 0.2f);

        DamageNumber(point + Vector3.up * 0.3f, amount, kill);
        Burst(point, g.sparkColor, kill ? 34 : 20, kill ? 11f : 8f, kill ? 0.5f : 0.36f, 0.4f);
        g.SpawnFlashPuff(point, kill ? 2.2f : 1.4f);

        if (target != null)
        {
            var r = target.GetComponent<HitReact>();
            if (r == null) r = target.gameObject.AddComponent<HitReact>();
            r.Punch(kill ? 1.4f : 1f);
        }
    }

    /// Best spot to show a hit on this object (middle of its body).
    public static Vector3 BodyPoint(Transform t)
    {
        if (t == null) return Vector3.zero;
        var r = t.GetComponent<HitReact>();
        if (r != null) return r.Center;
        Bounds b = new Bounds(t.position + Vector3.up, Vector3.zero);
        bool any = false;
        foreach (var rend in t.GetComponentsInChildren<Renderer>())
        {
            if (rend is ParticleSystemRenderer || rend is TrailRenderer || rend is LineRenderer) continue;
            if (!any) { b = rend.bounds; any = true; } else b.Encapsulate(rend.bounds);
        }
        Vector3 c = b.center;
        if (any) c.y = Mathf.Min(c.y, t.position.y + 2.2f);
        return c;
    }

    public static void HitStop(float seconds)
    {
        var g = I; if (g == null || Paused) return;
        g.hitStopUntil = Mathf.Max(g.hitStopUntil, Time.unscaledTime + seconds);
    }

    public static void SlowMo(float scale, float seconds)
    {
        var g = I; if (g == null) return;
        g.slowStart = Time.unscaledTime;
        g.slowUntil = Time.unscaledTime + seconds;
        g.slowScale = Mathf.Clamp(scale, 0.05f, 1f);
    }

    public static void Shake(float amount)
    {
        var g = I; if (g == null) return;
        g.trauma = Mathf.Clamp01(g.trauma + amount);
    }

    public static void Flash(Color c, float alpha, float decayPerSecond = 3f)
    {
        var g = I; if (g == null) return;
        g.flashColor = c;
        g.flashAlpha = Mathf.Max(g.flashAlpha, alpha);
        g.flashDecay = decayPerSecond;
    }

    public static void DamageNumber(Vector3 worldPos, float amount, bool big)
    {
        var g = I; if (g == null || amount <= 0f) return;
        if (g.popups.Count > 40) g.popups.RemoveAt(0);
        g.popups.Add(new Popup
        {
            pos = worldPos,
            text = Mathf.CeilToInt(amount).ToString(),
            color = big ? g.goldColor : Color.white,
            born = Time.unscaledTime,
            size = big ? 1.45f : 1f,
            drift = new Vector2(Random.Range(-0.5f, 0.5f), 0f)
        });
    }

    public static void TitleCard(string main, string sub, float seconds, bool letterbox, Color color)
    {
        var g = I; if (g == null) return;
        g.cardMain = main;
        g.cardSub = sub;
        g.cardColor = color;
        g.cardStart = Time.unscaledTime;
        g.cardLen = seconds;
        g.cardBars = letterbox;
    }

    /// Makes CameraFollow frame this target for a moment.
    public static void Focus(Transform t, float seconds)
    {
        var g = I; if (g == null || t == null) return;
        g.focusT = t;
        g.focusLen = seconds;
        g.focusUntil = Time.unscaledTime + seconds;
    }

    /// Used by CameraFollow. weight 0..1 (eases in and out).
    public static bool TryGetFocus(out Vector3 point, out float weight)
    {
        point = Vector3.zero; weight = 0f;
        var g = inst;
        if (g == null || g.focusT == null) return false;
        float left = g.focusUntil - Time.unscaledTime;
        if (left <= 0f) { g.focusT = null; return false; }
        float since = g.focusLen - left;
        weight = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(since / 0.5f)) * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(left / 0.7f));
        point = BodyPoint(g.focusT);
        return true;
    }

    public static float LetterboxAmount { get { return inst != null ? inst.bars : 0f; } }

    public static void RegisterBoss(Transform t, string bossName)
    {
        var g = I; if (g == null || t == null) return;
        foreach (var b in g.bosses) if (b.t == t) return;
        g.bosses.Add(new Boss { t = t, name = string.IsNullOrEmpty(bossName) ? t.name.Replace("(Clone)", "").Trim() : bossName });
    }

    public static void BossDefeated(Transform t)
    {
        var g = I; if (g == null || t == null) return;
        Boss boss = null;
        foreach (var b in g.bosses) if (b.t == t) boss = b;
        if (boss == null) { RegisterBoss(t, null); boss = g.bosses[g.bosses.Count - 1]; }
        if (boss.dead) return;
        boss.dead = true;
        boss.introduced = true;
        g.StartCoroutine(g.BossDefeatedRoutine(boss));
    }

    /// Fade to black, then load. Use instead of SceneManager.LoadScene for smooth transitions.
    public static void LoadScene(string sceneName)
    {
        var g = I;
        if (g == null) { SceneManager.LoadScene(sceneName); return; }
        if (g.sceneLoading) return;
        g.StartCoroutine(g.FadeAndLoad(sceneName, -1));
    }

    public static void LoadScene(int buildIndex)
    {
        var g = I;
        if (g == null) { SceneManager.LoadScene(buildIndex); return; }
        if (g.sceneLoading) return;
        g.StartCoroutine(g.FadeAndLoad(null, buildIndex));
    }

    public static void Burst(Vector3 pos, Color color, int count, float speed, float size, float life)
    {
        var g = I; if (g == null) return;
        g.SpawnBurst(pos, color, count, speed, size, life, 0.6f);
    }

    /// Ring of dust on the ground (jumps, landings, footsteps).
    public static void Dust(Vector3 pos, float strength)
    {
        var g = I; if (g == null) return;
        g.SpawnDust(pos, strength);
    }

    // ================================================================ update

    void Update()
    {
        UndoShake();
        UpdateTime();
        UpdateHero();
        UpdateBosses();
        UpdatePostFx();

        if (Input.GetKeyDown(KeyCode.Escape) && InGameplay()) SetPaused(!Paused);

        float dt = Time.unscaledDeltaTime;
        flashAlpha = Mathf.MoveTowards(flashAlpha, 0f, flashDecay * dt);
        hurtAlpha = Mathf.MoveTowards(hurtAlpha, 0f, 1.6f * dt);
        if (!sceneLoading) fadeAlpha = Mathf.MoveTowards(fadeAlpha, fadeTarget, dt / 0.6f);

        bool wantBars = cardMain != null && cardBars && Time.unscaledTime < cardStart + cardLen;
        bars = Mathf.MoveTowards(bars, wantBars ? 1f : 0f, dt / 0.45f);

        float life = 0.9f;
        popups.RemoveAll(p => Time.unscaledTime - p.born > life);
    }

    void UpdateTime()
    {
        if (Paused) { Time.timeScale = 0f; return; }

        float now = Time.unscaledTime;
        float scale = 1f;
        if (now < slowUntil)
        {
            float k = Mathf.InverseLerp(slowStart, slowUntil, now);
            float s = k < 0.55f ? slowScale : Mathf.Lerp(slowScale, 1f, Mathf.SmoothStep(0f, 1f, (k - 0.55f) / 0.45f));
            scale = Mathf.Min(scale, s);
        }
        if (now < hitStopUntil) scale = Mathf.Min(scale, 0.03f);

        if (scale < 0.999f)
        {
            Time.timeScale = scale;
            Time.fixedDeltaTime = baseFixedDelta * Mathf.Max(scale, 0.05f);
            controllingTime = true;
        }
        else if (controllingTime)
        {
            Time.timeScale = 1f;
            Time.fixedDeltaTime = baseFixedDelta;
            controllingTime = false;
        }
    }

    bool InGameplay()
    {
        return hero != null && !sceneLoading;
    }

    void SetPaused(bool p)
    {
        Paused = p;
        if (p)
        {
            Time.timeScale = 0f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            AudioListener.pause = true;
        }
        else
        {
            Time.timeScale = 1f;
            Time.fixedDeltaTime = baseFixedDelta;
            controllingTime = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            AudioListener.pause = false;
        }
    }

    // ---------------------------------------------------------------- hero health watch

    void UpdateHero()
    {
        if (hero == null)
        {
            if (Time.unscaledTime < nextHeroSearch) return;
            nextHeroSearch = Time.unscaledTime + 0.5f;
            hero = FindObjectOfType<ShadowHeroController>();
            if (hero == null) return;
            heroHealthSys = hero.GetComponent<HealthSystem>();
            if (heroHealthSys == null) heroHealthSys = hero.GetComponentInChildren<HealthSystem>();
            if (hero.GetComponent<HeroJuice>() == null) hero.gameObject.AddComponent<HeroJuice>();
            lastHeroFrac = -1f;
        }

        float frac = HeroHealthFraction();
        if (lastHeroFrac >= 0f && frac < lastHeroFrac - 0.0001f)
        {
            float lost = lastHeroFrac - frac;
            hurtAlpha = Mathf.Clamp(0.3f + lost * 1.2f, 0f, 0.55f);
            Shake(0.2f + lost * 0.6f);
            HitStop(0.04f);
            chromaKick = Mathf.Max(chromaKick, 0.4f);

            if (frac <= 0f)
            {
                SlowMo(0.25f, 2.2f);
                Shake(0.6f);
                Flash(hurtColor, 0.35f, 0.6f);
            }
        }
        lastHeroFrac = frac;
    }

    public static float HeroHealthFraction()
    {
        var g = inst;
        if (g == null || g.hero == null) return 1f;
        if (g.heroHealthSys != null && g.heroHealthSys.maxHealth > 0)
            return Mathf.Clamp01((float)g.heroHealthSys.currentHealth / g.heroHealthSys.maxHealth);
        return g.hero.maxHealth > 0f ? Mathf.Clamp01(g.hero.health / g.hero.maxHealth) : 1f;
    }

    public static Transform Hero { get { return inst != null && inst.hero != null ? inst.hero.transform : null; } }

    // ---------------------------------------------------------------- bosses

    void UpdateBosses()
    {
        if (hero == null) return;
        Camera cam = Camera.main;
        foreach (var b in bosses)
        {
            if (b.introduced || b.dead || b.t == null) continue;
            float d = Vector3.Distance(hero.transform.position, b.t.position);
            if (d > introDistance) continue;

            bool onScreen = true;
            if (cam != null)
            {
                Vector3 v = cam.WorldToViewportPoint(BodyPoint(b.t));
                onScreen = v.z > 0f && v.x > 0.05f && v.x < 0.95f && v.y > 0.05f && v.y < 0.95f;
            }
            if (!onScreen && d > introDistance * 0.5f) continue;

            b.introduced = true;
            TitleCard(b.name.ToUpper(), "boss", 3.2f, true, new Color(1f, 0.45f, 0.35f));
            Focus(b.t, 2.6f);
            SlowMo(0.45f, 1.4f);
            Shake(0.15f);
        }
    }

    IEnumerator BossDefeatedRoutine(Boss b)
    {
        HitStop(0.12f);
        Flash(Color.white, 0.7f, 1.6f);
        Shake(0.9f);
        chromaKick = 1f;
        SlowMo(0.18f, 2.6f);
        Focus(b.t, 2.8f);
        if (b.t != null) Burst(BodyPoint(b.t), goldColor, 60, 9f, 0.28f, 0.9f);

        yield return new WaitForSecondsRealtime(1.1f);
        TitleCard("VANQUISHED", b.name.ToUpper(), 3.6f, true, goldColor);
        yield return new WaitForSecondsRealtime(4.2f);

        foreach (var other in bosses) if (!other.dead && other.t != null) yield break;   // more bosses to beat
        if (flowStarted) yield break;
        flowStarted = true;

        if (FindObjectOfType<PortalLevelTransition>() != null)
        {
            TitleCard("THE PATH OPENS", "find the portal to continue", 3.5f, false, new Color(0.6f, 0.85f, 1f));
            yield break;
        }

        int next = SceneManager.GetActiveScene().buildIndex + 1;
        if (next > 0 && next < SceneManager.sceneCountInBuildSettings)
        {
            TitleCard("AREA CLEARED", "", 2.2f, false, Color.white);
            yield return new WaitForSecondsRealtime(2.4f);
            LoadScene(next);
        }
        else
        {
            TitleCard("THE END", "thank you for playing", 5.5f, true, goldColor);
            yield return new WaitForSecondsRealtime(6f);
            LoadScene(0);
        }
    }

    IEnumerator FadeAndLoad(string sceneName, int index)
    {
        sceneLoading = true;
        Paused = false;
        AudioListener.pause = false;
        while (fadeAlpha < 1f)
        {
            fadeAlpha = Mathf.MoveTowards(fadeAlpha, 1f, Time.unscaledDeltaTime / 0.55f);
            yield return null;
        }
        Time.timeScale = 1f;
        Time.fixedDeltaTime = baseFixedDelta;
        if (sceneName != null) SceneManager.LoadScene(sceneName);
        else SceneManager.LoadScene(index);
    }

    // ---------------------------------------------------------------- shake

    void UndoShake()
    {
        if (shakenCam != null)
        {
            shakenCam.position -= appliedPos;
            shakenCam.rotation = shakenCam.rotation * Quaternion.Inverse(appliedRot);
        }
        shakenCam = null;
        appliedPos = Vector3.zero;
        appliedRot = Quaternion.identity;
    }

    static float Noise(float t, float seed) { return Mathf.PerlinNoise(seed * 17.31f, t) * 2f - 1f; }

    // called by GameFeelLate, after every other script moved the camera
    public void ApplyShake()
    {
        trauma = Mathf.MoveTowards(trauma, 0f, 1.5f * Time.unscaledDeltaTime);
        if (trauma <= 0f || Paused) return;

        Camera cam = Camera.main;
        if (cam == null) return;

        float s = trauma * trauma;
        float t = Time.unscaledTime * 24f;
        Vector3 off = new Vector3(Noise(t, 1f), Noise(t, 2f), 0f) * 0.42f * s;
        appliedRot = Quaternion.Euler(Noise(t, 3f) * 1.6f * s, Noise(t, 4f) * 1.6f * s, Noise(t, 5f) * 3.5f * s);
        appliedPos = cam.transform.rotation * off;

        cam.transform.position += appliedPos;
        cam.transform.rotation = cam.transform.rotation * appliedRot;
        shakenCam = cam.transform;
    }

    // ================================================================ post-processing

    void SetupPostFx()
    {
        Camera cam = Camera.main;
        if (cam != null)
        {
            var data = cam.GetUniversalAdditionalCameraData();
            if (data != null)
            {
                data.renderPostProcessing = true;
                data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                data.antialiasingQuality = AntialiasingQuality.High;
            }
        }

        if (volume != null) return;

        var go = new GameObject("[GameFeel PostFX]");
        DontDestroyOnLoad(go);
        volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = -10f;   // scene volumes made by the team still win
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        volume.sharedProfile = profile;

        var tone = profile.Add<Tonemapping>(false);
        tone.mode.Override(TonemappingMode.Neutral);

        var bloom = profile.Add<Bloom>(false);
        bloom.threshold.Override(0.95f);
        bloom.intensity.Override(0.85f);
        bloom.scatter.Override(0.68f);

        colorAdj = profile.Add<ColorAdjustments>(false);
        colorAdj.postExposure.Override(0.15f);
        colorAdj.contrast.Override(14f);
        colorAdj.saturation.Override(10f);

        vignette = profile.Add<Vignette>(false);
        vignette.intensity.Override(0.3f);
        vignette.smoothness.Override(0.42f);
        vignette.color.Override(Color.black);

        chroma = profile.Add<ChromaticAberration>(false);
        chroma.intensity.Override(0.03f);
    }

    void UpdatePostFx()
    {
        if (volume == null) return;
        chromaKick = Mathf.MoveTowards(chromaKick, 0f, 2.5f * Time.unscaledDeltaTime);
        if (chroma != null) chroma.intensity.value = 0.03f + chromaKick * 0.35f;

        float low = 1f - Mathf.Clamp01(HeroHealthFraction() / 0.35f);   // 0 above 35% hp
        if (vignette != null)
        {
            float beat = low > 0f ? Mathf.Pow(Mathf.Abs(Mathf.Sin(Time.unscaledTime * 3.4f)), 6f) : 0f;
            vignette.intensity.value = 0.3f + low * (0.12f + 0.08f * beat) + hurtAlpha * 0.15f;
            vignette.color.value = Color.Lerp(Color.black, new Color(0.4f, 0f, 0.02f), Mathf.Max(low * 0.8f, hurtAlpha));
        }
        if (colorAdj != null)
            colorAdj.saturation.value = Paused ? -60f : Mathf.Lerp(10f, -15f, low * 0.7f);
    }

    // ================================================================ particles

    Material ParticleMat()
    {
        if (particleMat != null) return particleMat;
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh != null)
        {
            particleMat = new Material(sh);
            particleMat.SetFloat("_Surface", 1f);
            particleMat.SetFloat("_Blend", 2f);   // additive
            particleMat.SetOverrideTag("RenderType", "Transparent");
            particleMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            particleMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            particleMat.SetInt("_ZWrite", 0);
            particleMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            particleMat.renderQueue = (int)RenderQueue.Transparent;
            particleMat.SetTexture("_BaseMap", softDot);
            particleMat.SetColor("_BaseColor", new Color(2.2f, 2.2f, 2.2f, 1f));   // HDR so it glows with bloom
        }
        else
        {
            particleMat = new Material(Shader.Find("Sprites/Default"));
            particleMat.mainTexture = softDot;
        }
        return particleMat;
    }

    ParticleSystem NewSystem(string n, Vector3 pos)
    {
        var go = new GameObject(n);
        go.transform.position = pos;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.useUnscaledTime = false;
        var emission = ps.emission;
        emission.enabled = false;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = ParticleMat();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return ps;
    }

    void SpawnBurst(Vector3 pos, Color color, int count, float speed, float size, float life, float gravity)
    {
        var ps = NewSystem("FX_Burst", pos);
        var main = ps.main;
        main.duration = life;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.5f, life);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.5f, size);
        main.startColor = color;
        main.gravityModifier = gravity;
        main.maxParticles = count + 4;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.1f;

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));

        var limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.dampen = 0.12f;
        limit.limit = speed * 0.2f;

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.09f;
        r.lengthScale = 1.6f;

        ps.Emit(count);
        Destroy(ps.gameObject, life + 0.2f);
    }

    // one big soft glow that pops and fades, sells the impact
    void SpawnFlashPuff(Vector3 pos, float size)
    {
        var ps = NewSystem("FX_Impact", pos);
        var main = ps.main;
        main.duration = 0.2f;
        main.startLifetime = 0.16f;
        main.startSpeed = 0f;
        main.startSize = size;
        main.startColor = new Color(0.8f, 0.95f, 1f, 0.9f);
        main.maxParticles = 2;
        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.4f, 1f, 1.3f));
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                     new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
        ps.Emit(1);
        Destroy(ps.gameObject, 0.4f);
    }

    void SpawnDust(Vector3 pos, float strength)
    {
        var ps = NewSystem("FX_Dust", pos + Vector3.up * 0.05f);
        var main = ps.main;
        float life = 0.55f;
        main.duration = life;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f * strength, 2.8f * strength);
        main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.5f + 0.3f * strength);
        main.startColor = new Color(0.75f, 0.72f, 0.7f, 0.35f);
        main.gravityModifier = -0.05f;
        int count = Mathf.RoundToInt(Mathf.Lerp(6f, 22f, Mathf.Clamp01(strength)));
        main.maxParticles = count + 2;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.25f;
        shape.rotation = new Vector3(90f, 0f, 0f);
        shape.radiusThickness = 0f;

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.4f));

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                     new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;

        var limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.dampen = 0.2f;
        limit.limit = 0.3f;

        // dust is soft, not glowing
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = DustMat();

        ps.Emit(count);
        Destroy(ps.gameObject, life + 0.2f);
    }

    Material dustMat;
    Material DustMat()
    {
        if (dustMat != null) return dustMat;
        dustMat = new Material(Shader.Find("Sprites/Default"));
        dustMat.mainTexture = softDot;
        return dustMat;
    }

    // ================================================================ GUI

    void BuildTextures()
    {
        const int n = 256;
        vignetteTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / 1.4142f;
                float a = Mathf.Pow(Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, d)), 1.5f);
                px[y * n + x] = new Color(1f, 1f, 1f, a);
            }
        vignetteTex.SetPixels(px);
        vignetteTex.Apply();

        const int m = 64;
        softDot = new Texture2D(m, m, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var dp = new Color[m * m];
        for (int y = 0; y < m; y++)
            for (int x = 0; x < m; x++)
            {
                float dx = (x + 0.5f) / m * 2f - 1f, dy = (y + 0.5f) / m * 2f - 1f;
                float d = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                float a = Mathf.Pow(1f - d, 2f);
                dp[y * m + x] = new Color(1f, 1f, 1f, a);
            }
        softDot.SetPixels(dp);
        softDot.Apply();
    }

    void EnsureStyles()
    {
        if (popupStyle != null) return;
        popupStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        cardStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        cardSubStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Normal };
        menuTitleStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        hintStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
        buttonStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
    }

    static void Fill(Rect r, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }

    static void Shadowed(GUIStyle st, Rect r, string text, Color c, float shadow = 2f)
    {
        Color a = new Color(0f, 0f, 0f, c.a * 0.75f);
        st.normal.textColor = a;
        GUI.Label(new Rect(r.x + shadow, r.y + shadow, r.width, r.height), text, st);
        st.normal.textColor = c;
        GUI.Label(r, text, st);
    }

    static string Spaced(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            sb.Append(s[i]);
            if (i < s.Length - 1) sb.Append(s[i] == ' ' ? "  " : " ");
        }
        return sb.ToString();
    }

    void OnGUI()
    {
        GUI.depth = -1000;   // draw over every other OnGUI
        EnsureStyles();
        float W = Screen.width, H = Screen.height;
        if (Event.current.type == EventType.Repaint)
        {
            DrawPopups();

            if (hurtAlpha > 0.01f)
            {
                GUI.color = new Color(hurtColor.r, hurtColor.g, hurtColor.b, hurtAlpha);
                GUI.DrawTexture(new Rect(0, 0, W, H), vignetteTex);
                GUI.color = Color.white;
            }

            if (flashAlpha > 0.01f) Fill(new Rect(0, 0, W, H), new Color(flashColor.r, flashColor.g, flashColor.b, flashAlpha));

            if (bars > 0.001f)
            {
                float bh = H * 0.11f * Mathf.SmoothStep(0f, 1f, bars);
                Fill(new Rect(0, 0, W, bh), Color.black);
                Fill(new Rect(0, H - bh, W, bh), Color.black);
            }

            DrawCard(W, H);
        }

        if (Paused) DrawPauseMenu(W, H);

        if (Event.current.type == EventType.Repaint && fadeAlpha > 0.001f)
            Fill(new Rect(0, 0, W, H), new Color(0f, 0f, 0f, fadeAlpha));
    }

    void DrawPopups()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        float H = Screen.height;
        foreach (var p in popups)
        {
            float age = Time.unscaledTime - p.born;
            float k = age / 0.9f;
            Vector3 world = p.pos + Vector3.up * (1.1f * (1f - Mathf.Pow(1f - k, 3f))) + (Vector3)(p.drift * k);
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0f) continue;

            float pop = age < 0.1f ? Mathf.Lerp(1.9f, 1f, age / 0.1f) : 1f;
            float alpha = k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f;
            float dist = Mathf.Max(1f, sp.z);
            int size = Mathf.RoundToInt(Mathf.Clamp(H * 0.045f * p.size * pop * Mathf.Clamp(10f / dist, 0.55f, 1.3f), 10f, 120f));
            popupStyle.fontSize = size;
            Rect r = new Rect(sp.x - 150f, H - sp.y - size, 300f, size * 1.5f);
            Color c = p.color; c.a = alpha;
            Shadowed(popupStyle, r, p.text, c, Mathf.Max(1.5f, size * 0.06f));
        }
    }

    void DrawCard(float W, float H)
    {
        if (cardMain == null) return;
        float age = Time.unscaledTime - cardStart;
        if (age > cardLen) { cardMain = null; return; }

        float a = Mathf.Clamp01(age / 0.35f) * Mathf.Clamp01((cardLen - age) / 0.6f);
        float spread = Mathf.Lerp(0.92f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / 1.2f)));

        float cy = H * 0.42f;
        int big = Mathf.RoundToInt(H * 0.075f * spread);
        cardStyle.fontSize = big;
        Color main = cardColor; main.a = a;
        Shadowed(cardStyle, new Rect(0, cy - big * 0.75f, W, big * 1.5f), Spaced(cardMain), main, Mathf.Max(2f, big * 0.05f));

        // thin line that grows from the centre
        float lw = W * 0.34f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - 0.1f) / 0.6f));
        Fill(new Rect((W - lw) * 0.5f, cy + big * 0.8f, lw, Mathf.Max(1f, H * 0.002f)), new Color(main.r, main.g, main.b, a * 0.8f));

        if (!string.IsNullOrEmpty(cardSub))
        {
            int sm = Mathf.RoundToInt(H * 0.024f);
            cardSubStyle.fontSize = sm;
            float sa = a * Mathf.Clamp01((age - 0.35f) / 0.4f);
            Shadowed(cardSubStyle, new Rect(0, cy + big * 0.95f, W, sm * 2f), Spaced(cardSub.ToUpper()), new Color(0.92f, 0.92f, 0.95f, sa), 1.5f);
        }
    }

    void DrawPauseMenu(float W, float H)
    {
        if (Event.current.type == EventType.Repaint)
        {
            Fill(new Rect(0, 0, W, H), new Color(0.02f, 0.01f, 0.05f, 0.62f));
            GUI.color = new Color(0f, 0f, 0f, 0.8f);
            GUI.DrawTexture(new Rect(0, 0, W, H), vignetteTex);
            GUI.color = Color.white;
        }

        menuTitleStyle.fontSize = Mathf.RoundToInt(H * 0.07f);
        Shadowed(menuTitleStyle, new Rect(0, H * 0.22f, W, H * 0.1f), Spaced("PAUSED"), Color.white, 3f);

        string[] labels = { "RESUME", "RESTART", "MAIN MENU", "QUIT" };
        float bw = Mathf.Max(260f, W * 0.2f), bh = Mathf.Max(44f, H * 0.06f), gap = bh * 0.28f;
        float y = H * 0.4f;
        buttonStyle.fontSize = Mathf.RoundToInt(bh * 0.4f);

        for (int i = 0; i < labels.Length; i++)
        {
            Rect r = new Rect((W - bw) * 0.5f, y, bw, bh);
            bool hover = r.Contains(Event.current.mousePosition);
            if (Event.current.type == EventType.Repaint)
            {
                Fill(r, hover ? new Color(0.42f, 0.2f, 0.72f, 0.95f) : new Color(0.06f, 0.04f, 0.12f, 0.85f));
                Color border = new Color(0.45f, 0.9f, 1f, hover ? 0.95f : 0.45f);
                Fill(new Rect(r.x, r.y, r.width, 1.5f), border);
                Fill(new Rect(r.x, r.yMax - 1.5f, r.width, 1.5f), border);
                Fill(new Rect(r.x, r.y, 1.5f, r.height), border);
                Fill(new Rect(r.xMax - 1.5f, r.y, 1.5f, r.height), border);
                Shadowed(buttonStyle, r, Spaced(labels[i]), Color.white, 1.5f);
            }
            if (Event.current.type == EventType.MouseUp && Event.current.button == 0 && hover)
            {
                Event.current.Use();
                OnPauseButton(i);
            }
            y += bh + gap;
        }

        hintStyle.fontSize = Mathf.RoundToInt(H * 0.019f);
        Shadowed(hintStyle, new Rect(0, H * 0.86f, W, H * 0.05f),
            "WASD move   ·   SHIFT sprint   ·   SPACE jump   ·   LMB / R attack   ·   RMB / G sword combo   ·   T fireball   ·   Q teleport",
            new Color(1f, 1f, 1f, 0.7f), 1f);
    }

    void OnPauseButton(int i)
    {
        switch (i)
        {
            case 0: SetPaused(false); break;
            case 1: SetPaused(false); LoadScene(SceneManager.GetActiveScene().name); break;
            case 2: SetPaused(false); LoadScene(0); break;
            case 3:
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
                break;
        }
    }
}

// Runs after every other script each frame, so the shake goes on top of where the camera ended up.
[DefaultExecutionOrder(32000)]
public class GameFeelLate : MonoBehaviour
{
    void LateUpdate()
    {
        if (GameFeel.I != null) GameFeel.I.ApplyShake();
    }
}
