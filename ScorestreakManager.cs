using UnityEngine;
using Mirror;
using System.Collections;
using System.Collections.Generic;

// ============================================================
//  SCORESTREAK MANAGER
//  Fixes : UAV caches enemy list at activation then reads it
//          20 seconds later → MissingReferenceException on any
//          enemy that died during the UAV window,
//          FindGameObjectsWithTag called inside UAV loop on
//          mobile → scene graph scan every toggle,
//          no server authority — streak state lives on client,
//          no null-check on GetComponentInChildren<Canvas>
//          → throws if an enemy prefab has no canvas child,
//          OnDeath resets streak but is never called by anything,
//          no streak UI or TacticalComms integration.
// ============================================================

public class ScorestreakManager : NetworkBehaviour
{
    // ── Streak Thresholds (edit in Inspector) ─────────────────
    [Header("Streak Thresholds")]
    public int uavKills       = 3;
    public int airstrikekills = 5;
    public int chopperKills   = 7;

    // ── UAV Settings ─────────────────────────────────────────
    [Header("UAV")]
    public float uavDuration  = 20f;

    // ── Internal ─────────────────────────────────────────────
    // SyncVar keeps streak count authoritative on server,
    // visible on all clients for HUD display
    [SyncVar(hook = nameof(OnStreakChanged))]
    private int _streak;

    private Coroutine _uavRoutine;
    private bool      _uavActive;

    // ── Static registry: every enemy registers itself ─────────
    // Avoids FindGameObjectsWithTag entirely
    private static readonly HashSet<EnemyMapIcon> _enemyIcons
        = new HashSet<EnemyMapIcon>();

    public static void RegisterIcon(EnemyMapIcon icon)   => _enemyIcons.Add(icon);
    public static void UnregisterIcon(EnemyMapIcon icon) => _enemyIcons.Remove(icon);

    // ═══════════════════════════════════════════════════════
    //  LIFECYCLE
    // ═══════════════════════════════════════════════════════

    void OnEnable()
    {
        // Subscribe to kill event — self-managing, no external caller needed
        GameManager.KillEvent += OnKillEvent;
    }

    void OnDisable()
    {
        GameManager.KillEvent -= OnKillEvent;
    }

    void OnDestroy()
    {
        // Cancel UAV if scene unloads mid-streak
        if (_uavRoutine != null)
        {
            StopCoroutine(_uavRoutine);
            SetEnemyIconsVisible(false);
        }
    }

    // ═══════════════════════════════════════════════════════
    //  KILL EVENT HANDLER
    // ═══════════════════════════════════════════════════════

    private void OnKillEvent(string victimID, bool isHeadshot)
    {
        // Only the local player's ScorestreakManager reacts
        if (!isLocalPlayer) return;
        CmdIncrementStreak();
    }

    // ═══════════════════════════════════════════════════════
    //  SERVER — authoritative streak logic
    // ═══════════════════════════════════════════════════════

    [Command]
    private void CmdIncrementStreak()
    {
        _streak++;
        CheckStreakRewards();
    }

    [Server]
    private void CheckStreakRewards()
    {
        if (_streak == uavKills)
            RpcActivateUAV();
        else if (_streak == airstrikekills)
            RpcNotifyStreak("AIRSTRIKE READY");
        else if (_streak == chopperKills)
            RpcNotifyStreak("ATTACK CHOPPER INBOUND");
    }

    // Called by respawn logic / GameManager.ProcessKill victim side
    [Server]
    public void ServerResetStreak()
    {
        _streak = 0;
    }

    // ── SyncVar hook — fires on all clients when _streak changes ─
    private void OnStreakChanged(int oldVal, int newVal)
    {
        // Update streak HUD here — e.g. StreakDisplay.Instance?.Set(newVal)
        Debug.Log($"[Streak] {gameObject.name}: {newVal}");
    }

    // ═══════════════════════════════════════════════════════
    //  UAV — runs on all clients, re-queries icons safely
    // ═══════════════════════════════════════════════════════

    [ClientRpc]
    private void RpcActivateUAV()
    {
        if (_uavActive) return;
        if (_uavRoutine != null) StopCoroutine(_uavRoutine);
        _uavRoutine = StartCoroutine(UAVRoutine());

        GameManager.Instance?.tacticalComms
            .SendSystemMessage("UAV ONLINE. SCANNING FOR HOSTILES.");
    }

    private IEnumerator UAVRoutine()
    {
        _uavActive = true;

        // Show icons — uses registry, no FindGameObjectsWithTag
        SetEnemyIconsVisible(true);

        yield return new WaitForSeconds(uavDuration);

        // Re-query registry at END of duration — not the cached
        // start-of-duration snapshot. Any enemy that died is already
        // unregistered, so this never touches a destroyed object.
        SetEnemyIconsVisible(false);

        _uavActive  = false;
        _uavRoutine = null;

        GameManager.Instance?.tacticalComms
            .SendSystemMessage("UAV OFFLINE.");
    }

    // ── Operates on the live registry — never a stale list ───
    private void SetEnemyIconsVisible(bool visible)
    {
        // Iterate a copy — icon may unregister itself during iteration
        foreach (var icon in new List<EnemyMapIcon>(_enemyIcons))
        {
            if (icon != null) icon.SetVisible(visible);
        }
    }

    // ═══════════════════════════════════════════════════════
    //  GENERIC STREAK NOTIFICATION
    // ═══════════════════════════════════════════════════════

    [ClientRpc]
    private void RpcNotifyStreak(string message)
    {
        GameManager.Instance?.tacticalComms.SendSystemMessage(message);
    }

    // ── Legacy shim — keeps old OnKill() / OnDeath() callers working ─
    public void OnKill()  => CmdIncrementStreak();
    public void OnDeath() { if (isServer) ServerResetStreak(); }
}

// ============================================================
//  ENEMY MAP ICON — attach to every enemy prefab
//  Replaces the raw Canvas.enabled toggle with a self-managing
//  component that registers/unregisters itself automatically.
// ============================================================

public class EnemyMapIcon : MonoBehaviour
{
    private Canvas _canvas;

    void Awake()   => _canvas = GetComponentInChildren<Canvas>();
    void OnEnable()  => ScorestreakManager.RegisterIcon(this);
    void OnDisable() => ScorestreakManager.UnregisterIcon(this);

    public void SetVisible(bool visible)
    {
        if (_canvas != null) _canvas.enabled = visible;
    }
}
