using UnityEngine;

// Third-person orbit camera.
//  - mouse orbits, scroll zooms (same controls as before)
//  - smooth follow (the old version snapped every frame in Update, so its smoothing never showed)
//  - pulls in instead of going through walls
//  - widens the field of view a little while sprinting
//  - frames bosses during intro / defeat shots (GameFeel.Focus)
public class CameraFollow : MonoBehaviour
{
    public Transform target;
    public float height = 1.5f;
    public float distance = 8f;
    public float smoothSpeed = 12f;          // kept for old scenes; higher = tighter follow

    [Header("Rotate")]
    public float mouseSensitivity = 3f;
    public float minPitch = -10f;
    public float maxPitch = 70f;
    private float yaw;
    private float pitch = 25f;

    // Read by ShadowHeroController so WASD follows the mouse direction
    public float Yaw { get { return yaw; } }

    [Header("Zoom")]
    public float zoomSpeed = 4f;
    public float minDistance = 2f;
    public float maxDistance = 15f;

    [Header("Feel")]
    public float rotationSmoothing = 18f;    // higher = snappier mouse look
    public float collisionRadius = 0.3f;
    public float sprintFovBoost = 7f;
    public float cinematicPullBack = 2.5f;   // extra distance while framing a boss

    Camera cam;
    float baseFov;
    float fovVel;
    float smoothYaw, smoothPitch;
    Vector3 focusPos;
    Vector3 focusVel;
    float curDistance;
    float distVel;
    bool initialised;

    void Start()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        cam = GetComponent<Camera>();
        if (cam != null) baseFov = cam.fieldOfView;
        TryInit();
    }

    void TryInit()
    {
        if (initialised) return;
        if (target == null)
        {
            var hero = FindObjectOfType<ShadowHeroController>();
            if (hero != null) target = hero.transform;
        }
        if (target == null) return;

        yaw = smoothYaw = target.eulerAngles.y;   // start behind the hero
        smoothPitch = pitch;
        focusPos = target.position + Vector3.up * height;
        curDistance = distance;
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        transform.position = focusPos - rot * Vector3.forward * distance;
        transform.LookAt(focusPos);
        initialised = true;
    }

    void Update()
    {
        if (GameFeel.Paused) return;

        // click in the Game view to lock the mouse again (Esc now opens the pause menu)
        if (Input.GetMouseButtonDown(0) && Cursor.lockState != CursorLockMode.Locked)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    void LateUpdate()
    {
        TryInit();
        if (target == null) return;

        float dt = Time.unscaledDeltaTime;   // camera stays smooth during hit-stop / slow motion

        if (!GameFeel.Paused && Cursor.lockState == CursorLockMode.Locked)
        {
            yaw += Input.GetAxis("Mouse X") * mouseSensitivity;
            pitch -= Input.GetAxis("Mouse Y") * mouseSensitivity;
            pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
            distance = Mathf.Clamp(distance - Input.GetAxis("Mouse ScrollWheel") * zoomSpeed, minDistance, maxDistance);
        }

        float rk = 1f - Mathf.Exp(-rotationSmoothing * dt);
        smoothYaw = Mathf.LerpAngle(smoothYaw, yaw, rk);
        smoothPitch = Mathf.Lerp(smoothPitch, pitch, rk);

        // follow the hero, with a little lag so movement reads as weight
        Vector3 want = target.position + Vector3.up * height;
        float followTime = 1f / Mathf.Max(1f, smoothSpeed) * 0.9f;
        focusPos = Vector3.SmoothDamp(focusPos, want, ref focusVel, followTime, Mathf.Infinity, dt);
        if ((focusPos - want).sqrMagnitude > 100f) focusPos = want;   // teleport / respawn: snap

        // cinematic framing (boss intro / boss defeated)
        Vector3 look = focusPos;
        float wantDist = distance;
        Vector3 fp; float fw;
        if (GameFeel.TryGetFocus(out fp, out fw))
        {
            look = Vector3.Lerp(focusPos, fp, fw * 0.55f);
            wantDist += cinematicPullBack * fw;
        }

        Quaternion rot = Quaternion.Euler(smoothPitch, smoothYaw, 0f);
        Vector3 back = -(rot * Vector3.forward);

        // don't go through walls: pull in fast, ease back out slowly
        float allowed = WallDistance(focusPos, back, wantDist);
        if (allowed < curDistance) curDistance = allowed;
        else curDistance = Mathf.SmoothDamp(curDistance, allowed, ref distVel, 0.35f, Mathf.Infinity, dt);

        transform.position = focusPos + back * curDistance;
        transform.LookAt(look);

        // sprint FOV
        if (cam != null)
        {
            bool moving = Mathf.Abs(Input.GetAxis("Horizontal")) + Mathf.Abs(Input.GetAxis("Vertical")) > 0.1f;
            bool sprint = moving && !GameFeel.Paused && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
            float wantFov = baseFov + (sprint ? sprintFovBoost : 0f);
            cam.fieldOfView = Mathf.SmoothDamp(cam.fieldOfView, wantFov, ref fovVel, 0.25f, Mathf.Infinity, dt);
        }
    }

    float WallDistance(Vector3 from, Vector3 dir, float maxDist)
    {
        float best = maxDist;
        var hits = Physics.SphereCastAll(from, collisionRadius, dir, maxDist, ~0, QueryTriggerInteraction.Ignore);
        foreach (var h in hits)
        {
            if (h.collider == null) continue;
            Transform t = h.collider.transform;
            if (t.IsChildOf(target)) continue;
            if (h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic) continue;
            if (t.GetComponentInParent<EnemyHealth>() != null || t.GetComponentInParent<ArcherAI>() != null) continue;
            if (h.distance <= 0f) continue;   // started inside: ignore (avoids snapping onto the hero)
            best = Mathf.Min(best, h.distance - 0.05f);
        }
        return Mathf.Max(minDistance * 0.5f, best);
    }
}
