using UnityEngine;
using Mirror;

// ============================================================
//  PLAYER ANIMATOR BRIDGE
//  Fixes : Animator SetFloat every frame even when value unchanged
//          (wasted CPU on budget phones),
//          CmdSyncAnimation fired on every Space keydown with no
//          rate-limit (floods Mirror command queue),
//          RpcPlayAnimation re-triggers local player's animator
//          (double-animation glitch),
//          isSliding polled with Input.GetKey every frame instead
//          of reading the authoritative flag from PlayerMovement,
//          no OnEnable/OnDisable unsubscribe from KillEvent.
// ============================================================

[RequireComponent(typeof(Animator))]
public class PlayerAnimatorBridge : NetworkBehaviour
{
    // ── References (assign in Inspector) ─────────────────────
    [Header("References")]
    public PlayerMovement movement;
    public WeaponSystem   weapons;

    // ── Thresholds ───────────────────────────────────────────
    [Header("Tuning")]
    [Tooltip("Ignore speed changes smaller than this — prevents per-frame Animator writes while micro-drifting")]
    public float speedDeadzone  = 0.05f;

    [Tooltip("Minimum seconds between jump Commands sent to server")]
    public float jumpCmdCooldown = 0.4f;

    // ── Internal ─────────────────────────────────────────────
    private Animator _anim;
    private float    _lastSpeed     = -1f;
    private float    _lastJumpCmd   = -999f;
    private bool     _wasSliding;
    private bool     _wasFiring;

    // Animator parameter hashes — string lookup every frame is slow;
    // hashes are computed once and reused
    private static readonly int HashForwardSpeed = Animator.StringToHash("ForwardSpeed");
    private static readonly int HashJump         = Animator.StringToHash("Jump");
    private static readonly int HashIsSliding    = Animator.StringToHash("isSliding");
    private static readonly int HashFire         = Animator.StringToHash("Fire");
    private static readonly int HashDeath        = Animator.StringToHash("Death");

    // ═══════════════════════════════════════════════════════
    //  LIFECYCLE
    // ═══════════════════════════════════════════════════════

    void Awake()
    {
        _anim = GetComponent<Animator>();
    }

    void OnEnable()
    {
        // React to kills for a hit-confirm flinch on the victim side
        GameManager.KillEvent += OnKillEvent;
    }

    void OnDisable()
    {
        GameManager.KillEvent -= OnKillEvent;
    }

    // ═══════════════════════════════════════════════════════
    //  UPDATE — local player only, change-detected writes only
    // ═══════════════════════════════════════════════════════

    void Update()
    {
        // Only the local player drives input — remote players are
        // driven entirely by RPCs and SyncVars from the server
        if (!isLocalPlayer) return;

        HandleMovementAnim();
        HandleSlideAnim();
        HandleFireAnim();
        HandleJumpInput();
    }

    // ── Movement speed ───────────────────────────────────────
    private void HandleMovementAnim()
    {
        float speed = movement != null ? movement.GetCurrentVelocity() : 0f;

        // Only write to Animator when the value meaningfully changes —
        // eliminates the per-frame state machine evaluation on budget phones
        if (Mathf.Abs(speed - _lastSpeed) > speedDeadzone)
        {
            _anim.SetFloat(HashForwardSpeed, speed);
            _lastSpeed = speed;
        }
    }

    // ── Slide — reads authoritative flag, not raw Input ──────
    private void HandleSlideAnim()
    {
        // movement.isSliding is set by PlayerMovement (the authority),
        // not re-read from Input here — keeps animation in sync with physics
        bool sliding = movement != null && movement.isSliding;
        if (sliding != _wasSliding)
        {
            _anim.SetBool(HashIsSliding, sliding);
            _wasSliding = sliding;
        }
    }

    // ── Fire — change-detected trigger ───────────────────────
    private void HandleFireAnim()
    {
        bool firing = Input.GetButtonDown("Fire1");
        if (firing && !_wasFiring)
            _anim.SetTrigger(HashFire);
        _wasFiring = firing;
    }

    // ── Jump — rate-limited Command to server ────────────────
    private void HandleJumpInput()
    {
        if (!Input.GetKeyDown(KeyCode.Space)) return;
        if (Time.time - _lastJumpCmd < jumpCmdCooldown) return;
        if (movement != null && !movement.isGrounded) return;

        // Trigger locally immediately for responsiveness
        _anim.SetTrigger(HashJump);

        // Tell server — rate-limited so spam-pressing Space
        // cannot flood the Mirror command queue
        CmdSyncAnimation("Jump");
        _lastJumpCmd = Time.time;
    }

    // ═══════════════════════════════════════════════════════
    //  NETWORK — sync animations to remote clients
    // ═══════════════════════════════════════════════════════

    [Command]
    void CmdSyncAnimation(string triggerName)
    {
        RpcPlayAnimation(triggerName);
    }

    [ClientRpc]
    void RpcPlayAnimation(string triggerName)
    {
        // CRITICAL: skip the local player — they already played it
        // in Update. Without this guard the animation fires twice
        // locally, causing a visible double-flinch / stutter.
        if (isLocalPlayer) return;

        _anim.SetTrigger(Animator.StringToHash(triggerName));
    }

    // ═══════════════════════════════════════════════════════
    //  KILL EVENT — play death animation on this player
    //  when they are the victim
    // ═══════════════════════════════════════════════════════

    private void OnKillEvent(string victimID, bool isHeadshot)
    {
        // Only play death on the object whose name matches the victim
        if (gameObject.name != victimID) return;
        _anim.SetTrigger(HashDeath);
    }

    // ═══════════════════════════════════════════════════════
    //  PUBLIC HELPERS  (called by EmoteSystem, etc.)
    // ═══════════════════════════════════════════════════════

    /// <summary>
    /// Play any named animation state directly — used by EmoteSystem.
    /// Synced to all clients automatically.
    /// </summary>
    public void PlayNetworkedAnim(string triggerName)
    {
        if (!isLocalPlayer) return;
        _anim.SetTrigger(Animator.StringToHash(triggerName));
        CmdSyncAnimation(triggerName);
    }
}
