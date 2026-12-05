using System.Collections.Generic;
using UnityEngine;

// Added automatically by GameFeel.Hit to anything that gets hit.
// Gives a springy squash on the body and a quick white flash, then puts everything back exactly as it was.
[DefaultExecutionOrder(31000)]
public class HitReact : MonoBehaviour
{
    public float squash = 0.13f;
    public float flashTime = 0.11f;

    Transform visual;
    Vector3 baseScale;
    bool springing;
    float spring, springVel;

    readonly List<Renderer> rends = new List<Renderer>();
    readonly List<Material[]> originals = new List<Material[]>();
    bool flashing;
    float flashUntil;
    static Material flashMat;

    public Vector3 Center
    {
        get
        {
            Bounds b = new Bounds();
            bool any = false;
            foreach (var r in rends)
            {
                if (r == null || !r.enabled) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (!any) return transform.position + Vector3.up;
            Vector3 c = b.center;
            c.y = Mathf.Min(c.y, transform.position.y + 2.4f);
            return c;
        }
    }

    void Awake()
    {
        var anim = GetComponentInChildren<Animator>();
        visual = anim != null && anim.transform != transform ? anim.transform : null;
        if (visual == null)
        {
            // pick the child with the most renderers (the model), so colliders on the root are not scaled
            int best = 0;
            foreach (Transform c in transform)
            {
                int n = c.GetComponentsInChildren<Renderer>().Length;
                if (n > best) { best = n; visual = c; }
            }
        }
        if (visual == null) visual = transform;

        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
            if (r.GetComponent<TextMesh>() != null) continue;

            // a copy made while flashing (e.g. a boss cloning itself) carries the flash material: strip it
            var mats = r.sharedMaterials;
            if (mats.Length > 1 && flashMat != null && mats[mats.Length - 1] == flashMat)
            {
                var clean = new Material[mats.Length - 1];
                System.Array.Copy(mats, clean, clean.Length);
                r.sharedMaterials = clean;
            }

            // floating health bars and other flat quads should never flash
            var mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null && mf.sharedMesh.name == "Quad") continue;
            if (r.GetComponentInParent<Transform>() != null && r.transform.parent != null && r.transform.parent.name.Contains("HPBar")) continue;

            rends.Add(r);
        }
    }

    static Material FlashMat()
    {
        if (flashMat == null)
        {
            flashMat = new Material(Shader.Find("Sprites/Default"));
            flashMat.color = new Color(2.2f, 2.2f, 2.4f, 0.7f);   // HDR white, picks up bloom
            flashMat.renderQueue = 3100;
        }
        return flashMat;
    }

    public void Punch(float strength)
    {
        if (!enabled) return;
        if (visual == null) visual = transform;
        if (!springing) { baseScale = visual.localScale; springing = true; spring = 0f; }
        springVel += 26f * strength;
        StartFlash();
    }

    void StartFlash()
    {
        flashUntil = Time.unscaledTime + flashTime;
        if (flashing) return;
        flashing = true;
        originals.Clear();
        var fm = FlashMat();
        foreach (var r in rends)
        {
            if (r == null) { originals.Add(null); continue; }
            var mats = r.sharedMaterials;
            originals.Add(mats);
            var withFlash = new Material[mats.Length + 1];
            mats.CopyTo(withFlash, 0);
            withFlash[mats.Length] = fm;
            r.sharedMaterials = withFlash;
        }
    }

    void EndFlash()
    {
        if (!flashing) return;
        flashing = false;
        for (int i = 0; i < rends.Count && i < originals.Count; i++)
            if (rends[i] != null && originals[i] != null) rends[i].sharedMaterials = originals[i];
        originals.Clear();
    }

    void LateUpdate()
    {
        if (flashing && Time.unscaledTime >= flashUntil) EndFlash();

        if (!springing) return;
        if (visual == null) { springing = false; return; }   // model was swapped or destroyed
        // damped spring, real time so it still wobbles during hit-stop
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        springVel += (-260f * spring - 14f * springVel) * dt;
        spring += springVel * dt;

        if (Mathf.Abs(spring) < 0.002f && Mathf.Abs(springVel) < 0.02f)
        {
            springing = false;
            visual.localScale = baseScale;
            return;
        }
        float s = Mathf.Clamp(spring, -1f, 1f) * squash;
        visual.localScale = new Vector3(baseScale.x * (1f + s), baseScale.y * (1f - s * 0.9f), baseScale.z * (1f + s));
    }

    void OnDisable()
    {
        EndFlash();
        if (springing && visual != null) visual.localScale = baseScale;
        springing = false;
        spring = springVel = 0f;
    }
}
