using UnityEngine;

public class ArrowProjectile : MonoBehaviour
{
    public float speed = 24f;
    public float damage = 2f;
    public float hitRadius = 0.9f;
    public float lifetime = 5f;
    public bool isBossArrow = false;

    private Vector3 moveDir;
    private Transform playerTarget;
    private bool initialized = false;

    public void Init(Vector3 targetPos, float projectileSpeed, float projectileDamage, bool isBoss)
    {
        speed = projectileSpeed;
        damage = projectileDamage;
        isBossArrow = isBoss;

        Vector3 targetCenter = targetPos + Vector3.up * 0.9f;
        moveDir = (targetCenter - transform.position).normalized;
        if (moveDir != Vector3.zero)
            transform.rotation = Quaternion.LookRotation(moveDir);

        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p != null) playerTarget = p.transform;

        initialized = true;
    }

    bool stuck;
    public float length = 0.8f;

    // fly along a direction already set (arrow loosed from a bow)
    public void Launch(Vector3 dir, float projectileSpeed, float projectileDamage, bool isBoss)
    {
        speed = projectileSpeed; damage = projectileDamage; isBossArrow = isBoss;
        moveDir = dir.normalized;
        transform.rotation = Quaternion.LookRotation(moveDir);
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p != null) playerTarget = p.transform;
        initialized = true;
    }

    void Update()
    {
        if (!initialized || stuck) return;

        Vector3 step = moveDir * speed * Time.deltaTime;
        // stick into whatever it meets that is not an archer or the hero
        if (Physics.Raycast(transform.position, moveDir, out RaycastHit hit, step.magnitude + length * 0.5f, ~0, QueryTriggerInteraction.Ignore)
            && hit.collider.GetComponentInParent<ArcherAI>() == null && hit.collider.GetComponentInParent<ShadowHeroController>() == null)
        {
            Stick(hit);
            return;
        }
        transform.position += step;
        lifetime -= Time.deltaTime;
        if (lifetime <= 0f)
        {
            Destroy(gameObject);
            return;
        }

        if (playerTarget != null)
        {
            Vector3 heroCenter = playerTarget.position + Vector3.up * 0.9f;
            if ((heroCenter - transform.position).sqrMagnitude <= hitRadius * hitRadius)
            {
                var hero = playerTarget.GetComponent<ShadowHeroController>();
                if (hero != null)
                {
                    hero.TakeDamage(damage, false);
                }
                SpawnImpactEffect();
                Destroy(gameObject);
            }
        }
    }

    void Stick(RaycastHit hit)
    {
        stuck = true;
        // bury the head a little and leave the shaft quivering
        transform.position = hit.point - moveDir * length * 0.32f;
        transform.SetParent(hit.collider.transform, true);
        var trail = GetComponent<TrailRenderer>(); if (trail != null) trail.emitting = false;
        GameFeel.Dust(hit.point, 0.35f);
        StartCoroutine(Quiver());
        Destroy(gameObject, 4f);
    }

    System.Collections.IEnumerator Quiver()
    {
        Quaternion baseRot = transform.rotation;
        for (float t = 0f; t < 0.45f; t += Time.deltaTime)
        {
            float a = Mathf.Sin(t * 60f) * 6f * Mathf.Exp(-t * 9f);
            transform.rotation = baseRot * Quaternion.Euler(a, a * 0.5f, 0f);
            yield return null;
        }
        transform.rotation = baseRot;
    }

    // a proper arrow: wooden shaft, broadhead, three fletching vanes and a nock; length along +z, centred
    public static GameObject BuildArrowModel(float length, bool shadow, Color glow)
    {
        var root = new GameObject("Arrow");
        Shader lit = Shader.Find("Universal Render Pipeline/Lit"); if (lit == null) lit = Shader.Find("Standard");
        Material Mat(Color c, Color e, float smooth)
        {
            var m = new Material(lit) { color = c };
            m.SetFloat("_Smoothness", smooth);
            if (e.maxColorComponent > 0f) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", e); }
            return m;
        }
        GameObject Part(PrimitiveType type, Vector3 pos, Vector3 scale, Quaternion rot, Material m)
        {
            var g = GameObject.CreatePrimitive(type);
            Object.Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(root.transform, false);
            g.transform.localPosition = pos * length; g.transform.localScale = scale * length; g.transform.localRotation = rot;
            var r = g.GetComponent<Renderer>(); r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return g;
        }
        var wood = Mat(shadow ? new Color(0.16f, 0.1f, 0.14f) : new Color(0.42f, 0.27f, 0.16f), Color.black, 0.35f);
        var steel = Mat(shadow ? new Color(0.22f, 0.12f, 0.3f) : new Color(0.7f, 0.7f, 0.72f), shadow ? glow * 2.2f : Color.black, 0.85f);
        var feather = Mat(shadow ? new Color(0.3f, 0.06f, 0.42f) : new Color(0.85f, 0.85f, 0.8f), shadow ? glow * 0.6f : Color.black, 0.2f);

        Part(PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.016f, 0.47f, 0.016f), Quaternion.Euler(90, 0, 0), wood);
        // broadhead: two crossed flat diamonds
        Part(PrimitiveType.Cube, new Vector3(0, 0, 0.5f), new Vector3(0.05f, 0.004f, 0.05f), Quaternion.Euler(0, 45, 0), steel);
        Part(PrimitiveType.Cube, new Vector3(0, 0, 0.5f), new Vector3(0.004f, 0.05f, 0.05f), Quaternion.Euler(0, 0, 0) * Quaternion.AngleAxis(45, Vector3.right), steel);
        Part(PrimitiveType.Cylinder, new Vector3(0, 0, 0.47f), new Vector3(0.024f, 0.012f, 0.024f), Quaternion.Euler(90, 0, 0), steel);
        // fletching
        for (int i = 0; i < 3; i++)
        {
            var q = Quaternion.AngleAxis(i * 120f, Vector3.forward);
            Part(PrimitiveType.Cube, new Vector3(0, 0, -0.38f) + q * new Vector3(0, 0.022f, 0), new Vector3(0.003f, 0.034f, 0.14f), q, feather);
        }
        Part(PrimitiveType.Cube, new Vector3(0, 0, -0.495f), new Vector3(0.022f, 0.022f, 0.02f), Quaternion.identity, steel);
        return root;
    }

    // loose an arrow from an exact pose (BowRig nocked arrow)
    public static GameObject Loose(Vector3 pos, Quaternion rot, Vector3 aimPoint, float length, float speed, float damage, bool isBoss, Color glow)
    {
        var arrowObj = BuildArrowModel(length, true, glow);
        arrowObj.name = isBoss ? "BossArrow" : "ArcherArrow";
        arrowObj.transform.SetPositionAndRotation(pos, rot);
        TrailRenderer trail = arrowObj.AddComponent<TrailRenderer>();
        trail.time = 0.22f;
        trail.startWidth = length * 0.05f;
        trail.endWidth = 0f;
        trail.minVertexDistance = 0.05f;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Shader spriteSh = Shader.Find("Sprites/Default");
        trail.material = new Material(spriteSh);
        trail.colorGradient = new Gradient
        {
            colorKeys = new[] { new GradientColorKey(Color.Lerp(glow, Color.white, 0.4f), 0f), new GradientColorKey(glow, 1f) },
            alphaKeys = new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) }
        };
        var proj = arrowObj.AddComponent<ArrowProjectile>();
        proj.length = length;
        proj.hitRadius = Mathf.Max(0.9f, length * 0.3f);
        Vector3 dir = aimPoint - pos;
        proj.Launch(dir.sqrMagnitude > 0.01f ? dir : rot * Vector3.forward, speed, damage, isBoss);
        return arrowObj;
    }

    void SpawnImpactEffect()
    {
        GameObject spark = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        spark.name = "ArrowHitSpark";
        Destroy(spark.GetComponent<Collider>());
        spark.transform.position = transform.position;
        spark.transform.localScale = Vector3.one * (isBossArrow ? 0.6f : 0.35f);

        Shader sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Standard");
        var rend = spark.GetComponent<Renderer>();
        if (rend != null)
        {
            rend.material = new Material(sh) { color = isBossArrow ? new Color(1f, 0.2f, 0.3f) : new Color(1f, 0.8f, 0.2f) };
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        Destroy(spark, 0.2f);
    }

    public static GameObject CreateDefaultArrow(Vector3 origin, Vector3 target, float speed, float damage, bool isBoss)
    {
        GameObject arrowObj = new GameObject(isBoss ? "BossArrow" : "ArcherArrow");
        arrowObj.transform.position = origin;

        // Visual shaft
        GameObject shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(shaft.GetComponent<Collider>());
        shaft.transform.SetParent(arrowObj.transform, false);
        shaft.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        shaft.transform.localScale = isBoss ? new Vector3(0.08f, 0.7f, 0.08f) : new Vector3(0.04f, 0.45f, 0.04f);

        // Visual tip
        GameObject tip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(tip.GetComponent<Collider>());
        tip.transform.SetParent(arrowObj.transform, false);
        tip.transform.localPosition = new Vector3(0f, 0f, isBoss ? 0.7f : 0.45f);
        tip.transform.localScale = isBoss ? new Vector3(0.2f, 0.2f, 0.35f) : new Vector3(0.12f, 0.12f, 0.22f);

        Shader sh = Shader.Find("Universal Render Pipeline/Lit");   // "Standard" renders pink under URP
        if (sh == null) sh = Shader.Find("Standard");
        Color shaftColor = new Color(0.35f, 0.22f, 0.15f);
        Color tipColor = isBoss ? new Color(0.95f, 0.15f, 0.25f) : new Color(0.9f, 0.75f, 0.2f);

        var shaftRend = shaft.GetComponent<Renderer>();
        if (shaftRend != null) shaftRend.material = new Material(sh) { color = shaftColor };

        var tipRend = tip.GetComponent<Renderer>();
        if (tipRend != null)
        {
            var mat = new Material(sh) { color = tipColor };
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", tipColor * 1.5f);
            tipRend.material = mat;
        }

        // Trail
        TrailRenderer trail = arrowObj.AddComponent<TrailRenderer>();
        trail.time = 0.25f;
        trail.startWidth = isBoss ? 0.2f : 0.1f;
        trail.endWidth = 0.01f;
        Shader spriteSh = Shader.Find("Sprites/Default");
        trail.material = new Material(spriteSh != null ? spriteSh : sh) { color = tipColor };

        var proj = arrowObj.AddComponent<ArrowProjectile>();
        proj.Init(target, speed, damage, isBoss);

        return arrowObj;
    }
}
