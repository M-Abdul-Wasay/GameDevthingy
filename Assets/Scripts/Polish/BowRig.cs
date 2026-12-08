using UnityEngine;

// A real bowstring and a nocked arrow for an archer whose bow is part of the skinned mesh.
// The string runs between the two bow tips (stored in the bow hand's local space) and is pulled by the drawing hand
// between the OnBowNock and OnBowRelease animation events; after release it snaps back and vibrates.
public class BowRig : MonoBehaviour
{
    public Transform bowHand;
    public Transform stringHand;
    public Vector3 tipA;                       // bow hand local space
    public Vector3 tipB;
    public float arrowLength = 0.86f;          // metres on the unscaled model
    public Color stringColor = new Color(0.82f, 0.68f, 1f);
    public Color glowColor = new Color(0.65f, 0.25f, 1f);

    LineRenderer line;
    GameObject nocked;
    bool drawn;
    float sinceRelease = 99f;
    ArcherAI ai;

    float Scale => transform.lossyScale.x;

    void Awake()
    {
        ai = GetComponent<ArcherAI>();
        var go = new GameObject("BowString");
        go.transform.SetParent(transform, false);
        line = go.AddComponent<LineRenderer>();
        line.positionCount = 3;
        line.useWorldSpace = true;
        line.numCapVertices = 2;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var sh = Shader.Find("Sprites/Default");
        line.material = new Material(sh) { color = stringColor };
        line.widthMultiplier = 0.007f * Scale;

        nocked = ArrowProjectile.BuildArrowModel(arrowLength * Scale, true, glowColor);
        nocked.name = "NockedArrow";
        nocked.transform.SetParent(transform, true);
        nocked.SetActive(false);
    }

    void OnDisable() { if (nocked != null) nocked.SetActive(false); }

    // animation event: the arrow goes on the string
    public void OnBowNock() { drawn = true; if (nocked != null) nocked.SetActive(true); }

    // animation event: loose
    public void OnBowRelease()
    {
        if (!drawn) return;
        drawn = false;
        sinceRelease = 0f;
        Vector3 pos = nocked.transform.position; Quaternion rot = nocked.transform.rotation;
        nocked.SetActive(false);
        if (ai != null) ai.LooseArrow(pos, rot);
    }

    public bool IsDrawn => drawn;

    // cancel (hit react / death interrupts the shot)
    public void Cancel() { drawn = false; if (nocked != null) nocked.SetActive(false); }

    void LateUpdate()
    {
        if (bowHand == null || line == null) return;
        Vector3 a = bowHand.TransformPoint(tipA), b = bowHand.TransformPoint(tipB);
        Vector3 rest = (a + b) * 0.5f;
        Vector3 mid = rest;
        if (drawn && stringHand != null)
        {
            mid = stringHand.position;
        }
        else if (sinceRelease < 1f)
        {
            sinceRelease += Time.deltaTime;
            // the string slaps forward past rest, then rings out
            Vector3 toGrip = (bowHand.position - rest);
            float amp = 0.05f * Scale * Mathf.Exp(-sinceRelease * 9f) * Mathf.Sin(sinceRelease * 75f);
            mid = rest + toGrip.normalized * amp;
        }
        line.SetPosition(0, a); line.SetPosition(1, mid); line.SetPosition(2, b);
        line.widthMultiplier = 0.007f * Scale;

        if (drawn && nocked != null && nocked.activeSelf)
        {
            Vector3 grip = bowHand.position;
            Vector3 fwd = grip - mid; if (fwd.sqrMagnitude < 1e-6f) fwd = transform.forward;
            fwd.Normalize();
            float len = arrowLength * Scale;
            nocked.transform.SetPositionAndRotation(mid + fwd * len * 0.5f, Quaternion.LookRotation(fwd, Vector3.up));
        }
    }
}
