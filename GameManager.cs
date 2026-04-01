using UnityEngine;
using UnityEngine.SceneManagement;
using Mirror;
using System;
using System.Collections;
using System.Collections.Generic;

// ============================================================
//  GAME MANAGER — Unified Singleton
//  Merges: _GAME_MANAGER.txt + 7__GameManager.cs + game_manager_update.txt
//  Fixes : duplicate singleton, missing DontDestroyOnLoad,
//          CouponSystem conflict, ProcessKill signature mismatch,
//          static KillEvent leak, fire-and-forget Firebase writes,
//          AntiFarm not resetting between matches.
// ============================================================

public class GameManager : NetworkBehaviour
{
    // ── Singleton ────────────────────────────────────────────
    public static GameManager Instance { get; private set; }

    // ── Core Systems (assign in Inspector) ───────────────────
    [Header("Economy & Progression")]
    public GameStore          gameStore;
    public MilestoneSystem    milestones;
    public SeasonManager      seasonManager;
    public LordExchangeSystem coupons;       // ONE coupon system — CouponSystem deleted

    [Header("Anti-Cheat & Fair Play")]
    public AntiFarmSystem     antiFarm;

    [Header("Cloud")]
    public FirebaseManager    cloud;

    [Header("UI & Feedback")]
    public TacticalComms      tacticalComms;

    // ── Match State (synced to all clients) ──────────────────
    [Header("Match Settings")]
    public float matchDuration = 600f;       // 10 minutes

    [SyncVar(hook = nameof(OnTimerChanged))]
    public float matchTimer;

    [SyncVar]
    public int totalTeamKills;

    // ── Kill Event (the one static event — subscribers MUST use OnEnable/OnDisable) ──
    // Usage in any MonoBehaviour:
    //   void OnEnable()  => GameManager.KillEvent += HandleKill;
    //   void OnDisable() => GameManager.KillEvent -= HandleKill;
    public delegate void KillDelegate(string victimID, bool isHeadshot);
    public static event KillDelegate KillEvent;

    // ── Match state flag ─────────────────────────────────────
    private bool _matchRunning;

    // ═══════════════════════════════════════════════════════
    //  LIFECYCLE
    // ═══════════════════════════════════════════════════════

    void Awake()
    {
        // Duplicate guard — only one GameManager survives scene loads
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        // Clear the static event so no stale subscribers survive
        KillEvent = null;
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        StartMatch();
    }

    // ── Scene transition cleanup ─────────────────────────────
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // Reset per-match systems when a new map loads
        if (scene.name.StartsWith("Map_"))
        {
            antiFarm?.ResetForNewMatch();
            StartMatch();
        }
    }

    // ═══════════════════════════════════════════════════════
    //  MATCH FLOW
    // ═══════════════════════════════════════════════════════

    void StartMatch()
    {
        if (!isServer) return;
        matchTimer    = matchDuration;
        totalTeamKills = 0;
        _matchRunning  = true;
    }

    void Update()
    {
        if (!isServer || !_matchRunning) return;

        matchTimer -= Time.deltaTime;
        if (matchTimer <= 0f)
        {
            matchTimer    = 0f;
            _matchRunning = false;
            EndMatch();
        }
    }

    void OnTimerChanged(float oldVal, float newVal)
    {
        // Hook fires on clients when SyncVar changes — update HUD here if needed
    }

    [Server]
    void EndMatch()
    {
        antiFarm?.ResetForNewMatch();
        RpcOnMatchEnd();
    }

    [ClientRpc]
    void RpcOnMatchEnd()
    {
        tacticalComms?.SendSystemMessage("MATCH OVER. RETURNING TO LOBBY.");
        // Add MVP camera / end screen trigger here
    }

    // ═══════════════════════════════════════════════════════
    //  KILL PROCESSING  (single authoritative signature)
    // ═══════════════════════════════════════════════════════

    /// <summary>
    /// Call from WeaponSystem when a confirmed hit occurs.
    /// SERVER ONLY — Mirror [Server] attribute enforces this.
    /// </summary>
    [Server]
    public void ProcessKill(GameObject killerObj, GameObject victimObj, bool isHeadshot = false)
    {
        if (killerObj == null || victimObj == null) return;

        string victimID = victimObj.name;

        // A. Anti-farm gate — rejects repeated kills on same target
        if (!antiFarm.IsValidKill(victimID)) return;

        // B. Economy
        gameStore.AddCurrency(100);

        // C. Coupon drop (15% chance) — single system, no conflict
        if (UnityEngine.Random.Range(0, 100) < 15)
        {
            coupons.AddCoupons(1);
            TargetNotifyCoupon(killerObj.GetComponent<NetworkIdentity>()?.connectionToClient);

            if (coupons.GetCoupons() >= 100)
                TargetNotifyExchangeReady(killerObj.GetComponent<NetworkIdentity>()?.connectionToClient);
        }

        // D. Progression
        milestones.AddKill();
        seasonManager.AddXP(150);
        totalTeamKills++;

        // E. Scorestreak — null-safe
        killerObj.GetComponent<ScorestreakManager>()?.OnKill();

        // F. Broadcast kill event (all subscribers notified — ScorestreakManager,
        //    TacticalComms, UI, etc. subscribe via OnEnable/OnDisable)
        KillEvent?.Invoke(victimID, isHeadshot);

        // G. Notify the killer's client for local feedback
        var killerConn = killerObj.GetComponent<NetworkIdentity>()?.connectionToClient;
        TargetConfirmKill(killerConn, isHeadshot);

        // H. Throttled cloud save (FirebaseManager batches these)
        cloud.MarkDirty(milestones.totalKills, gameStore.GetCurrency());
    }

    // ── Targeted RPCs (fire only on the killer's device) ────

    [TargetRpc]
    void TargetConfirmKill(NetworkConnection conn, bool isHeadshot)
    {
        tacticalComms?.OnKillConfirmed(1);
    }

    [TargetRpc]
    void TargetNotifyCoupon(NetworkConnection conn)
    {
        tacticalComms?.OnCouponReceived();
    }

    [TargetRpc]
    void TargetNotifyExchangeReady(NetworkConnection conn)
    {
        tacticalComms?.SendSystemMessage("ENCRYPTED DATA DECODED: ARMORY IS OPEN.");
    }

    // ═══════════════════════════════════════════════════════
    //  WELCOME GIFT  (runs once per player on first login)
    // ═══════════════════════════════════════════════════════

    public void GrantStartupBonus(GameObject player)
    {
        coupons.GrantLordlyWelcome();           // 100 starter coupons, one-time guard inside
        tacticalComms?.OnCouponReceived();
    }
}
