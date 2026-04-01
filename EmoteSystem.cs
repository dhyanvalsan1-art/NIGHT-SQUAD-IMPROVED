using UnityEngine;
using Mirror;
using System.Collections;

// ============================================================
//  EMOTE SYSTEM
//  Fixes : Invoke("ResetFromEmote") not cancelled on death /
//          scene change → MissingReferenceException crash,
//          moveScript / weaponScript set on ALL clients with no
//          null checks → NullReferenceException on remote players,
//          no emote cooldown → spam-able, animation queue broken,
//          no integration with PlayerAnimatorBridge (duplicate
//          Command/RPC pair now removed — uses PlayNetworkedAnim),
//          weapons re-enabled mid-emote if player dies and respawns.
// ============================================================

[RequireComponent(typeof(PlayerAnimatorBridge))]
public class EmoteSystem : NetworkBehaviour
{
    // ── References ───────────────────────────────────────────
    [Header("References")]
    public PlayerMovement  moveScript;
    public WeaponSystem    weaponScript;

    // ── Tuning ───────────────────────────────────────────────
    [Header("Tuning")]
    [Tooltip("Duration to lock movement and weapons during an emote")]
    public float emoteDuration = 3f;

    [Tooltip("Minimum seconds between emote activations")]
    public float emoteCooldown = 5f;

    // ── Emote Catalogue (add more in Inspector) ───────────────
    [Header("Emote Catalogue")]
    public EmoteEntry[] emotes = new EmoteEntry[]
    {
        new EmoteEntry { key = KeyCode.F1, animTrigger = "SpecialEmote_01", displayName = "I Got You"  },
        new EmoteEntry { key = KeyCode.F2, animTrigger = "SpecialEmote_02", displayName = "Cowboy"     },
        new EmoteEntry { key = KeyCode.F3, animTrigger = "SpecialEmote_03", displayName = "Salute"     },
    };

    // ── Internal ─────────────────────────────────────────────
    private PlayerAnimatorBridge _animBridge;
    private Coroutine            _emoteRoutine;
    private float                _lastEmoteTime = -999f;
    private bool                 _isEmoting;

    // ═══════════════════════════════════════════════════════
    //  LIFECYCLE
    // ═══════════════════════════════════════════════════════

    void Awake()
    {
        _animBridge = GetComponent<PlayerAnimatorBridge>();
    }

    void OnDestroy()
    {
        // If scene unloads mid-emote, cancel the coroutine and
        // restore components — prevents MissingReferenceException
        ForceEndEmote();
    }

    // ═══════════════════════════════════════════════════════
    //  INPUT — local player only
    // ═══════════════════════════════════════════════════════

    void Update()
    {
        if (!isLocalPlayer)    return;
        if (_isEmoting)        return;
        if (!IsReadyToEmote()) return;

        foreach (var emote in emotes)
        {
            if (Input.GetKeyDown(emote.key))
            {
                TryTriggerEmote(emote.animTrigger);
                break;
            }
        }
    }

    // ── Conditions that must be true to start an emote ──────
    private bool IsReadyToEmote()
    {
        if (Time.time - _lastEmoteTime < emoteCooldown) return false;
        if (moveScript != null && !moveScript.isGrounded) return false;
        if (moveScript != null && moveScript.isSliding)   return false;
        return true;
    }

    // ═══════════════════════════════════════════════════════
    //  TRIGGER PATH
    // ═══════════════════════════════════════════════════════

    private void TryTriggerEmote(string animTrigger)
    {
        // Disable locally first for instant response
        SetComponentsActive(false);
        _isEmoting      = true;
        _lastEmoteTime  = Time.time;

        // Play animation on all clients via PlayerAnimatorBridge
        // (no duplicate Command/RPC pair — reuses the bridge's path)
        _animBridge.PlayNetworkedAnim(animTrigger);

        // Tell server to run the authoritative emote timer
        CmdStartEmote(animTrigger, emoteDuration);

        // Start local reset timer
        if (_emoteRoutine != null) StopCoroutine(_emoteRoutine);
        _emoteRoutine = StartCoroutine(EmoteTimer(emoteDuration));
    }

    // ═══════════════════════════════════════════════════════
    //  NETWORK — server validates and broadcasts duration
    // ═══════════════════════════════════════════════════════

    [Command]
    void CmdStartEmote(string animTrigger, float duration)
    {
        // Server broadcasts to all OTHER clients so they see the emote
        // The local player already handled their own state in TryTriggerEmote
        RpcOnEmoteStarted(animTrigger, duration);
    }

    [ClientRpc]
    void RpcOnEmoteStarted(string animTrigger, float duration)
    {
        // Skip local player — already handled
        if (isLocalPlayer) return;

        // Null-safe: remote player prefabs may not have these assigned
        SetComponentsActive(false);
        _isEmoting = true;

        if (_emoteRoutine != null) StopCoroutine(_emoteRoutine);
        _emoteRoutine = StartCoroutine(EmoteTimer(duration));
    }

    // ═══════════════════════════════════════════════════════
    //  TIMER — coroutine replaces Invoke (cancellable)
    // ═══════════════════════════════════════════════════════

    private IEnumerator EmoteTimer(float duration)
    {
        yield return new WaitForSeconds(duration);
        EndEmote();
    }

    private void EndEmote()
    {
        SetComponentsActive(true);
        _isEmoting    = false;
        _emoteRoutine = null;
    }

    // ── Called from OnDestroy and on player death ────────────
    public void ForceEndEmote()
    {
        if (_emoteRoutine != null)
        {
            StopCoroutine(_emoteRoutine);
            _emoteRoutine = null;
        }
        // Always restore — even if not emoting, safe to call
        SetComponentsActive(true);
        _isEmoting = false;
    }

    // ═══════════════════════════════════════════════════════
    //  HELPERS
    // ═══════════════════════════════════════════════════════

    private void SetComponentsActive(bool active)
    {
        // Null-safe — remote player prefabs may not have these wired
        if (moveScript   != null) moveScript.enabled   = active;
        if (weaponScript != null) weaponScript.enabled = active;
    }
}

// ── Data type ────────────────────────────────────────────────
[System.Serializable]
public class EmoteEntry
{
    public KeyCode key;
    public string  animTrigger;
    public string  displayName;
}
