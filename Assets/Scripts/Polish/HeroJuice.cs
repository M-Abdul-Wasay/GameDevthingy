using UnityEngine;

// Added to the hero automatically by GameFeel.
// Watches how the hero moves (no changes to the controller needed) and adds:
//   - stretch on take-off, squash on landing (harder fall = bigger squash + shake)
//   - dust puffs on jump, landing and while sprinting
[DefaultExecutionOrder(30500)]
public class HeroJuice : MonoBehaviour
{
    public float stretch = 0.12f;
    public float landSquash = 0.2f;
    public float stepInterval = 0.27f;

    Transform visual;
    Vector3 baseScale;
    Vector3 lastPos;
    float vy, prevVy;
    bool airborne;
    float airTime, fallSpeed;
    float spring, springVel;
    float nextStep;
    ShadowHeroController hero;

    void Start()
    {
        hero = GetComponent<ShadowHeroController>();
        var anim = GetComponentInChildren<Animator>();
        visual = anim != null && anim.transform != transform ? anim.transform : null;
        if (visual == null)
        {
            int best = 0;
            foreach (Transform c in transform)
            {
                if (c.name == "PlayerHPBar") continue;
                int n = c.GetComponentsInChildren<Renderer>().Length;
                if (n > best) { best = n; visual = c; }
            }
        }
        if (visual == null) visual = transform;
        baseScale = visual.localScale;
        lastPos = transform.position;
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0.00001f) return;   // paused / hit-stop

        Vector3 p = transform.position;
        Vector3 delta = p - lastPos;
        lastPos = p;

        // a teleport or respawn: ignore the jump in position
        if (delta.magnitude > 4f) { airborne = false; vy = 0f; return; }

        prevVy = vy;
        vy = delta.y / dt;
        float hSpeed = new Vector2(delta.x, delta.z).magnitude / dt;
        bool dead = hero != null && hero.isDead;

        if (!airborne)
        {
            if (vy > 2.5f && prevVy < 1f)            // take-off
            {
                airborne = true;
                airTime = 0f;
                fallSpeed = 0f;
                springVel -= 9f;                      // stretch up
                GameFeel.Dust(p, 0.6f);
            }
            else if (hSpeed > 6.2f && !dead && Time.time >= nextStep)   // sprint dust
            {
                nextStep = Time.time + stepInterval;
                GameFeel.Dust(p - transform.forward * 0.2f, 0.3f);
            }
        }
        else
        {
            airTime += dt;
            if (vy < 0f) fallSpeed = Mathf.Max(fallSpeed, -vy);
            if (airTime > 0.08f && Mathf.Abs(vy) < 0.3f && prevVy < -0.5f)   // landed
            {
                airborne = false;
                float k = Mathf.Clamp01(fallSpeed / 14f);
                springVel += 10f + 22f * k;           // squash down
                GameFeel.Dust(p, 0.5f + k);
                if (k > 0.45f) GameFeel.Shake(0.12f + 0.25f * k);
            }
            if (airTime > 4f) airborne = false;
        }

        // spring: positive = squash (wide + short), negative = stretch (thin + tall)
        float sdt = Mathf.Min(dt, 0.05f);
        springVel += (-220f * spring - 15f * springVel) * sdt;
        spring += springVel * sdt;

        if (airborne && vy > 0.5f) spring = Mathf.Lerp(spring, -0.6f, 10f * sdt);   // hold a little stretch while rising

        float s = Mathf.Clamp(spring, -1f, 1f);
        float squash = s > 0f ? s * landSquash : s * stretch;
        visual.localScale = new Vector3(baseScale.x * (1f + squash * 0.8f), baseScale.y * (1f - squash), baseScale.z * (1f + squash * 0.8f));
    }

    void OnDisable()
    {
        if (visual != null) visual.localScale = baseScale;
    }
}
