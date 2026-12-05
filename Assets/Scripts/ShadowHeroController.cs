using UnityEngine;
using System.Collections;
using UnityEngine.SceneManagement;

public enum PlayerForm { Shadow, TimeWarp, Eternal }

public class ShadowHeroController : MonoBehaviour
{
    [Header("General Stats")]
    public PlayerForm currentForm = PlayerForm.TimeWarp;
    public float health = 20f;
    public float maxHealth = 20f;
    public float essence = 0f;
    public float maxEssence = 100f;
    public bool isDead = false;

    [Header("Movement")]
    public float moveSpeed = 5f;

    [Header("Walls")]
    public float wallRadius = 0.3f;
    public float wallHeight = 0.9f;

    [Header("Jump")]
    public KeyCode jumpKey = KeyCode.Space;
    public float jumpForce = 6f;
    public float gravity = -20f;

    [Header("Visuals")]
    public Renderer characterRenderer;
    public Material shadowMat, timeMat, eternalMat;

    [Header("Combat Settings")]
    public float attackRange = 2.5f;
    public float swordDamage = 1f;       // 1 HP damage per sword hit
    public float fireDamage = 3f;        // 3 HP damage per fire charge
    public float fireCooldown = 5.0f;    // 5 seconds reload time
    public float swordCooldown = 0.22f;  // Continuous sword hitting rate

    public KeyCode swordAttackKey = KeyCode.R;
    public KeyCode fireAttackKey = KeyCode.T;

    private float swordTimer = 0f;
    private float fireTimer = 0f;

    private PlayerAnimationController pAnim;
    private CameraFollow camFollow;

    private float verticalVelocity;
    private bool isGrounded;
    private float startY;

    // Procedural Floating Health Bar (Above Head - just like enemies, NO numbers)
    private Transform hpBarRoot;
    private Transform hpBarForeground;

    // Textures for OnGUI HUD
    private Texture2D texBg;
    private Texture2D texHealth;
    private Texture2D texFire;
    private Texture2D texFireReady;

    void Awake()
    {
        pAnim = GetComponent<PlayerAnimationController>();
        if (Camera.main != null)
            camFollow = Camera.main.GetComponent<CameraFollow>();

        InitGuiTextures();
    }

    void Start()
    {
        startY = transform.position.y;
        health = maxHealth;
        UpdateVisuals();
        CreateHealthBar();
    }

    void Update()
    {
        if (GameFeel.Paused) return;

        if (isDead)
        {
            if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.R))
            {
                RestartLevel();
            }
            return;
        }

        // Update Timers
        if (swordTimer > 0f) swordTimer -= Time.deltaTime;
        if (fireTimer > 0f) fireTimer -= Time.deltaTime;

        HandleMovement();
        HandleJump();
        HandleAttack();
        HandleFormSwitching();
        UpdateHealthBar();
    }

    void HandleMovement()
    {
        float moveX = Input.GetAxis("Horizontal");
        float moveZ = Input.GetAxis("Vertical");

        float yaw = camFollow != null ? camFollow.Yaw : 0f;
        Quaternion yawRot = Quaternion.Euler(0f, yaw, 0f);
        Vector3 forward = yawRot * Vector3.forward;
        Vector3 right = yawRot * Vector3.right;

        Vector3 moveDir = (forward * moveZ + right * moveX).normalized;
        bool moving = moveDir.magnitude > 0.1f;
        bool isSprinting = moving && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
        float currentSpeed = isSprinting ? (moveSpeed * 1.6f) : moveSpeed;

        if (moving)
        {
            Vector3 step = moveDir * currentSpeed * Time.deltaTime;
            transform.position += WallCheck.Allowed(transform, step, wallRadius, wallHeight);
            Quaternion targetRotation = Quaternion.LookRotation(moveDir);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, Time.deltaTime * 10f);
        }

        if (pAnim != null)
        {
            pAnim.SetWalking(moving && isGrounded && !isSprinting);
            pAnim.SetRunning(moving && isGrounded && isSprinting);
        }
    }

    void HandleJump()
    {
        float groundY;
        if (!TryGetGroundY(out groundY)) groundY = startY;

        isGrounded = transform.position.y <= groundY + 0.05f && verticalVelocity <= 0f;

        if (isGrounded)
        {
            verticalVelocity = 0f;
            if (Input.GetKeyDown(jumpKey))
            {
                verticalVelocity = jumpForce;
                isGrounded = false;
            }
        }
        else
        {
            verticalVelocity += gravity * Time.deltaTime;
        }

        Vector3 p = transform.position;
        p.y += verticalVelocity * Time.deltaTime;

        if (p.y <= groundY && verticalVelocity <= 0f)
        {
            p.y = groundY;
            verticalVelocity = 0f;
        }

        transform.position = p;
    }

    bool TryGetGroundY(out float y)
    {
        y = 0f;
        Vector3 origin = transform.position + Vector3.up * 1f;
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 200f, ~0, QueryTriggerInteraction.Ignore);

        bool found = false;
        float best = float.NegativeInfinity;
        foreach (var h in hits)
        {
            if (h.transform.IsChildOf(transform)) continue;
            if (h.point.y > best)
            {
                best = h.point.y;
                found = true;
            }
        }

        if (found) y = best;
        return found;
    }

    void HandleAttack()
    {
        // 1. Sword Attack via R button (or Left Mouse Button) - continuous hitting
        if ((Input.GetKey(swordAttackKey) || Input.GetMouseButton(0)) && swordTimer <= 0f)
        {
            PerformSwordAttack();
        }

        // 2. Fire Throw via T button (5 second reload time)
        if (Input.GetKeyDown(fireAttackKey))
        {
            if (fireTimer <= 0f)
            {
                PerformFireAttack();
            }
            else
            {
                fireDeniedFlash = 0.35f;   // HUD shakes the fire bar instead of logging
            }
        }
    }

    readonly System.Collections.Generic.HashSet<MonoBehaviour> struckThisSwing = new System.Collections.Generic.HashSet<MonoBehaviour>();
    float fireDeniedFlash;
    float hudHealth = -1f, hudTrail = -1f;

    void PerformSwordAttack()
    {
        swordTimer = swordCooldown;

        if (pAnim != null) pAnim.TriggerAttack();

        // one hit per enemy per swing (an enemy with several colliders used to take damage several times)
        struckThisSwing.Clear();
        Vector3 strikeCenter = transform.position + transform.forward * 1.2f + Vector3.up * 0.9f;
        Collider[] hits = Physics.OverlapSphere(strikeCenter, attackRange);
        foreach (var hit in hits)
        {
            if (hit.CompareTag("Player") || hit.transform.IsChildOf(transform)) continue;

            ArcherAI archer = hit.GetComponentInParent<ArcherAI>();
            if (archer != null && struckThisSwing.Add(archer))
            {
                archer.TakeDamage(swordDamage); // 1 HP reduction (GameFeel shows the sparks)
                essence += 5f;
                if (essence > maxEssence) essence = maxEssence;
            }

            BossAI boss = hit.GetComponentInParent<BossAI>();
            if (boss != null && struckThisSwing.Add(boss))
            {
                boss.TakeDamage(swordDamage); // only wakes him; EnemyHealth takes the real damage
                essence += 5f;
                if (essence > maxEssence) essence = maxEssence;
            }
        }
    }

    void PerformFireAttack()
    {
        fireTimer = fireCooldown; // 5 seconds

        if (pAnim != null) pAnim.TriggerAttack();
        GameFeel.Shake(0.08f);

        Vector3 origin = transform.position + Vector3.up * 1.2f + transform.forward * 0.8f;
        Vector3 dir = transform.forward;

        PlayerFireCharge.SpawnFireball(origin, dir, 22f, fireDamage); // 3 HP reduction
    }

    void HandleFormSwitching()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1)) SetForm(PlayerForm.Shadow);
        if (Input.GetKeyDown(KeyCode.Alpha2)) SetForm(PlayerForm.TimeWarp);
        if (Input.GetKeyDown(KeyCode.Alpha3)) SetForm(PlayerForm.Eternal);
    }

    public void SetForm(PlayerForm newForm)
    {
        currentForm = newForm;
        UpdateVisuals();
        Debug.Log("Hero Form switched to: " + currentForm);
    }

    public void EvolveForm(PlayerForm newForm)
    {
        SetForm(newForm);
        Debug.Log("Hero Evolved to: " + currentForm);
    }

    void UpdateVisuals()
    {
        if (characterRenderer == null) return;

        switch (currentForm)
        {
            case PlayerForm.Shadow:
                characterRenderer.material = shadowMat;
                moveSpeed = 8f;
                break;
            case PlayerForm.TimeWarp:
                characterRenderer.material = timeMat;
                moveSpeed = 5f;
                break;
            case PlayerForm.Eternal:
                characterRenderer.material = eternalMat;
                moveSpeed = 3f;
                break;
        }
    }

    public void TakeDamage(float amount, bool isFire = false)
    {
        if (isDead) return;

        health -= amount;

        if (health <= 0f)
        {
            health = 0f;
            Die();
        }
    }

    void Die()
    {
        if (isDead) return;
        isDead = true;
        Debug.Log("Hero has fallen!");

        if (pAnim != null)
        {
            pAnim.SetWalking(false);
            pAnim.SetRunning(false);
            pAnim.TriggerDeath();
        }

        Collider col = GetComponent<Collider>();
        if (col != null) col.enabled = false;

        StartCoroutine(AutoRestartRoutine());
    }

    IEnumerator AutoRestartRoutine()
    {
        yield return new WaitForSeconds(3.5f);
        RestartLevel();
    }

    void RestartLevel()
    {
        GameFeel.LoadScene(SceneManager.GetActiveScene().name);
    }

    // Procedural Floating Health Bar (Above Head - just like ArcherAI, NO numbers)
    void CreateHealthBar()
    {
        hpBarRoot = new GameObject("PlayerHPBar").transform;
        hpBarRoot.SetParent(transform, false);
        hpBarRoot.localPosition = Vector3.up * 2.3f;

        GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(bg.GetComponent<Collider>());
        bg.transform.SetParent(hpBarRoot, false);
        bg.transform.localScale = new Vector3(0.9f, 0.09f, 1f);

        Shader sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Standard");

        var bgRend = bg.GetComponent<Renderer>();
        if (bgRend != null) bgRend.material = new Material(sh) { color = new Color(0.1f, 0.1f, 0.1f, 0.85f) };

        GameObject fg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(fg.GetComponent<Collider>());
        fg.transform.SetParent(hpBarRoot, false);
        fg.transform.localPosition = new Vector3(0f, 0f, -0.01f);
        fg.transform.localScale = new Vector3(0.87f, 0.06f, 1f);

        var fgRend = fg.GetComponent<Renderer>();
        if (fgRend != null) fgRend.material = new Material(sh) { color = new Color(0.15f, 0.85f, 0.4f) };

        hpBarForeground = fg.transform;
    }

    void UpdateHealthBar()
    {
        if (hpBarRoot == null) return;

        if (Camera.main != null)
        {
            hpBarRoot.rotation = Quaternion.LookRotation(hpBarRoot.position - Camera.main.transform.position);
        }

        if (hpBarForeground != null)
        {
            float pct = Mathf.Clamp01(health / maxHealth);
            float fullWidth = 0.87f;
            hpBarForeground.localScale = new Vector3(fullWidth * pct, hpBarForeground.localScale.y, 1f);
            hpBarForeground.localPosition = new Vector3(-fullWidth * (1f - pct) * 0.5f, 0f, -0.01f);
        }
    }

    void InitGuiTextures()
    {
        texBg = MakeTex(2, 2, new Color(0.08f, 0.08f, 0.08f, 0.85f));
        texHealth = MakeTex(2, 2, new Color(0.15f, 0.85f, 0.35f, 0.95f));
        texFire = MakeTex(2, 2, new Color(0.4f, 0.2f, 0.05f, 0.8f));
        texFireReady = MakeTex(2, 2, new Color(1f, 0.45f, 0.05f, 0.95f));
    }

    Texture2D MakeTex(int width, int height, Color col)
    {
        Color[] pix = new Color[width * height];
        for (int i = 0; i < pix.Length; i++) pix[i] = col;
        Texture2D result = new Texture2D(width, height);
        result.SetPixels(pix);
        result.Apply();
        return result;
    }

    HealthSystem hudHealthSys;
    bool hudChecked;
    GUIStyle hudLabel, hudSmall, deadStyle, restartStyle;

    static void HudFill(Rect r, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    static void HudText(GUIStyle st, Rect r, string text, Color c)
    {
        st.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.8f);
        GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), text, st);
        st.normal.textColor = c;
        GUI.Label(r, text, st);
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        if (GameFeel.LetterboxAmount > 0.5f) return;   // keep cinematic shots clean

        if (!hudChecked)
        {
            hudChecked = true;
            hudHealthSys = GetComponent<HealthSystem>();
            if (hudHealthSys == null) hudHealthSys = GetComponentInChildren<HealthSystem>();
        }
        if (hudLabel == null)
        {
            hudLabel = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            hudSmall = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
        }

        float S = Mathf.Clamp(Screen.height / 1080f, 0.7f, 2f);
        float x = 28f * S, y = 26f * S;
        float barWidth = 320f * S, barHeight = 22f * S;
        bool otherBar = hudHealthSys != null && hudHealthSys.showHealthBar;

        if (!otherBar)
        {
            float pct = Mathf.Clamp01(health / Mathf.Max(0.01f, maxHealth));
            if (hudHealth < 0f) { hudHealth = pct; hudTrail = pct; }
            hudHealth = Mathf.MoveTowards(hudHealth, pct, Time.unscaledDeltaTime * 2.5f);
            hudTrail = hudTrail > hudHealth ? Mathf.MoveTowards(hudTrail, hudHealth, Time.unscaledDeltaTime * 0.6f) : hudHealth;

            hudSmall.fontSize = Mathf.RoundToInt(13f * S);
            HudText(hudSmall, new Rect(x, y - 2f * S, 200f * S, 18f * S), "H E R O", new Color(0.85f, 0.95f, 1f, 0.95f));
            y += 18f * S;

            HudFill(new Rect(x - 3f * S, y - 3f * S, barWidth + 6f * S, barHeight + 6f * S), new Color(0f, 0f, 0f, 0.85f));
            HudFill(new Rect(x, y, barWidth, barHeight), new Color(0.1f, 0.05f, 0.07f, 0.95f));
            HudFill(new Rect(x, y, barWidth * hudTrail, barHeight), new Color(1f, 0.85f, 0.45f, 0.9f));

            Color fill = Color.Lerp(new Color(0.85f, 0.1f, 0.15f), new Color(0.2f, 0.85f, 0.45f), hudHealth);
            if (hudHealth < 0.3f)
            {
                float pulse = 0.7f + 0.3f * Mathf.Sin(Time.unscaledTime * 8f);
                fill *= pulse; fill.a = 1f;
            }
            HudFill(new Rect(x, y, barWidth * hudHealth, barHeight), fill);
            HudFill(new Rect(x, y, barWidth * hudHealth, barHeight * 0.42f), new Color(1f, 1f, 1f, 0.2f));
            for (int i = 1; i < 10; i++)
                HudFill(new Rect(x + barWidth * i / 10f, y + barHeight * 0.55f, 1f, barHeight * 0.45f), new Color(0f, 0f, 0f, 0.35f));
            y += barHeight + 10f * S;
        }
        else
        {
            y = hudHealthSys.barPosition.y + hudHealthSys.barSize.y + 12f;
            x = hudHealthSys.barPosition.x;
        }

        // Fire charge
        float firePct = 1f - Mathf.Clamp01(fireTimer / fireCooldown);
        float fireWidth = 190f * S, fireHeight = 9f * S;
        float shakeX = fireDeniedFlash > 0f ? Mathf.Sin(Time.unscaledTime * 90f) * 4f * S * (fireDeniedFlash / 0.35f) : 0f;
        fireDeniedFlash = Mathf.Max(0f, fireDeniedFlash - Time.unscaledDeltaTime);
        float fx = x + shakeX;

        hudSmall.fontSize = Mathf.RoundToInt(12f * S);
        bool ready = firePct >= 1f;
        Color labelC = ready ? new Color(1f, 0.75f, 0.35f, 1f) : new Color(1f, 1f, 1f, 0.6f);
        HudText(hudSmall, new Rect(fx, y, 200f * S, 16f * S), ready ? "F I R E B A L L   [T]   R E A D Y" : "F I R E B A L L   [T]", labelC);
        y += 17f * S;

        HudFill(new Rect(fx - 2f * S, y - 2f * S, fireWidth + 4f * S, fireHeight + 4f * S), new Color(0f, 0f, 0f, 0.8f));
        Color fc = ready ? new Color(1f, 0.5f, 0.08f) : new Color(0.55f, 0.27f, 0.07f);
        if (ready) fc = Color.Lerp(fc, new Color(1f, 0.85f, 0.4f), 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5f));
        if (fireDeniedFlash > 0f) fc = Color.Lerp(fc, Color.red, 0.6f);
        HudFill(new Rect(fx, y, fireWidth * firePct, fireHeight), fc);

        // Controls hint for the first seconds of a level
        float t = Time.timeSinceLevelLoad;
        if (t < 12f)
        {
            float a = Mathf.Clamp01((t - 1f) / 0.8f) * Mathf.Clamp01((12f - t) / 1.5f);
            if (a > 0.01f)
            {
                var hint = new GUIStyle(hudSmall) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(15f * S) };
                float hy = Screen.height - 54f * S;
                HudFill(new Rect(0, hy - 8f * S, Screen.width, 40f * S), new Color(0f, 0f, 0f, 0.35f * a));
                HudText(hint, new Rect(0, hy, Screen.width, 24f * S),
                    "WASD  move     SHIFT  sprint     SPACE  jump     LMB  attack     RMB  combo     T  fireball     Q  teleport     ESC  pause",
                    new Color(1f, 1f, 1f, 0.85f * a));
            }
        }

        // If player is dead, show defeat banner
        if (isDead)
        {
            if (deadStyle == null)
            {
                deadStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                restartStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            }
            HudFill(new Rect(0, Screen.height * 0.36f, Screen.width, Screen.height * 0.2f), new Color(0f, 0f, 0f, 0.55f));
            deadStyle.fontSize = Mathf.RoundToInt(Screen.height * 0.08f);
            HudText(deadStyle, new Rect(0, Screen.height * 0.37f, Screen.width, Screen.height * 0.12f), "Y O U   D I E D", new Color(0.9f, 0.12f, 0.12f, 1f));
            restartStyle.fontSize = Mathf.RoundToInt(Screen.height * 0.022f);
            HudText(restartStyle, new Rect(0, Screen.height * 0.49f, Screen.width, Screen.height * 0.05f), "press SPACE or R to rise again", new Color(1f, 1f, 1f, 0.8f));
        }
    }
}
