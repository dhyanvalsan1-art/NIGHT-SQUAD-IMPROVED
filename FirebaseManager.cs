using UnityEngine;
using Firebase;
using Firebase.Auth;
using Firebase.Database;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;

// ============================================================
//  FIREBASE MANAGER
//  Fixes : 2 separate SetValueAsync calls fired per kill
//          → 10+ async DB writes per 10-second burst,
//          fire-and-forget Tasks with no error handling
//          → silent data loss on network drop,
//          SystemInfo.deviceUniqueIdentifier as user ID
//          → breaks on iOS 16+ (returns zeros), collides
//          across shared devices,
//          no retry logic → one bad connection = lost progress,
//          no offline resilience → progress lost if app killed
//          mid-write.
// ============================================================

public class FirebaseManager : MonoBehaviour
{
    // ── State ────────────────────────────────────────────────
    private DatabaseReference _db;
    private string            _userId;
    private bool              _firebaseReady;

    // ── Dirty flag & pending data ────────────────────────────
    private bool _dirty;
    private long _pendingKills;
    private long _pendingCoins;
    private int  _pendingSeasonXP;
    private int  _pendingRank;

    // ── Retry queue ──────────────────────────────────────────
    private readonly Queue<Func<Task>> _retryQueue = new();
    private bool                       _retrying;

    // ── Tuning ───────────────────────────────────────────────
    [Header("Tuning")]
    [Tooltip("Seconds between batched cloud saves — increase on budget phones")]
    public float saveInterval   = 5f;

    [Tooltip("Max retry attempts before a write is dropped")]
    public int   maxRetries     = 3;

    [Tooltip("Seconds between retry attempts")]
    public float retryDelaySecs = 8f;

    // ── PlayerPrefs offline backup keys ──────────────────────
    private const string PP_KILLS  = "fb_pending_kills";
    private const string PP_COINS  = "fb_pending_coins";
    private const string PP_XP     = "fb_pending_xp";
    private const string PP_RANK   = "fb_pending_rank";
    private const string PP_DIRTY  = "fb_dirty";

    // ═══════════════════════════════════════════════════════
    //  LIFECYCLE
    // ═══════════════════════════════════════════════════════

    void Start()
    {
        StartCoroutine(InitFirebase());
    }

    void OnApplicationPause(bool paused)
    {
        // App going to background on mobile — flush immediately
        if (paused && _dirty) FlushLocalBackup();
    }

    void OnApplicationQuit()
    {
        if (_dirty) FlushLocalBackup();
    }

    void OnDestroy()
    {
        CancelInvoke(nameof(FlushToCloud));
    }

    // ═══════════════════════════════════════════════════════
    //  INITIALISATION
    // ═══════════════════════════════════════════════════════

    private IEnumerator InitFirebase()
    {
        // Firebase SDK requires dependency check before any DB access
        var checkTask = FirebaseApp.CheckAndFixDependenciesAsync();
        yield return new WaitUntil(() => checkTask.IsCompleted);

        if (checkTask.Result != DependencyStatus.Available)
        {
            Debug.LogError($"[Firebase] Dependencies unavailable: {checkTask.Result}");
            yield break;
        }

        _db = FirebaseDatabase.DefaultInstance.RootReference;

        // Resolve user ID — prefer Firebase Auth UID over device ID
        _userId = ResolveUserId();

        _firebaseReady = true;
        Debug.Log($"[Firebase] Ready. UserID: {_userId}");

        // Recover any unsaved data from last session
        RecoverLocalBackup();

        // Start the periodic save ticker
        InvokeRepeating(nameof(FlushToCloud), saveInterval, saveInterval);
    }

    // ── User ID resolution — Auth UID preferred ─────────────
    private string ResolveUserId()
    {
        var auth = FirebaseAuth.DefaultInstance;
        if (auth?.CurrentUser != null)
            return auth.CurrentUser.UserId;

        // Fallback: stable anonymous ID stored in PlayerPrefs
        // Better than SystemInfo.deviceUniqueIdentifier which
        // returns zeros on iOS 16+ and collides on shared devices
        const string key = "fb_anon_uid";
        if (!PlayerPrefs.HasKey(key))
            PlayerPrefs.SetString(key, Guid.NewGuid().ToString());
        return PlayerPrefs.GetString(key);
    }

    // ═══════════════════════════════════════════════════════
    //  PUBLIC API — called by GameManager (server-side)
    // ═══════════════════════════════════════════════════════

    /// <summary>
    /// Mark data as dirty. Does NOT write to Firebase immediately —
    /// writes are batched every saveInterval seconds.
    /// </summary>
    public void MarkDirty(long kills, long coins, int seasonXP = 0, int rank = 0)
    {
        _pendingKills   = kills;
        _pendingCoins   = coins;
        _pendingSeasonXP = seasonXP;
        _pendingRank    = rank;
        _dirty          = true;
    }

    // ── Legacy single-call shim (keeps old SaveData() callers working) ──
    public void SaveData(long kills, long coins)
        => MarkDirty(kills, coins);

    // ═══════════════════════════════════════════════════════
    //  BATCHED WRITE — called by InvokeRepeating
    // ═══════════════════════════════════════════════════════

    private async void FlushToCloud()
    {
        if (!_firebaseReady || !_dirty) return;

        // Snapshot current pending values
        long kills   = _pendingKills;
        long coins   = _pendingCoins;
        int  xp      = _pendingSeasonXP;
        int  rank    = _pendingRank;
        _dirty = false;  // optimistic clear — re-set on failure

        var payload = new Dictionary<string, object>
        {
            { "kills",     kills  },
            { "currency",  coins  },
            { "seasonXP",  xp     },
            { "rank",      rank   },
            { "lastSeen",  DateTimeOffset.UtcNow.ToUnixTimeSeconds() }
        };

        await WriteWithRetry(
            () => _db.Child("users").Child(_userId).UpdateChildrenAsync(payload),
            kills, coins, xp, rank
        );
    }

    // ═══════════════════════════════════════════════════════
    //  RETRY WRAPPER
    // ═══════════════════════════════════════════════════════

    private async Task WriteWithRetry(
        Func<Task> write,
        long kills, long coins, int xp, int rank,
        int attempt = 1)
    {
        try
        {
            await write();
            // Success — clear local backup
            ClearLocalBackup();
            Debug.Log($"[Firebase] Saved: kills={kills} coins={coins}");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Firebase] Write failed (attempt {attempt}/{maxRetries}): {e.Message}");

            if (attempt < maxRetries)
            {
                // Re-mark dirty so the next tick retries
                _dirty        = true;
                _pendingKills = kills;
                _pendingCoins = coins;
                _pendingSeasonXP = xp;
                _pendingRank  = rank;

                // Back off before next attempt
                await Task.Delay(TimeSpan.FromSeconds(retryDelaySecs * attempt));
                await WriteWithRetry(write, kills, coins, xp, rank, attempt + 1);
            }
            else
            {
                Debug.LogError("[Firebase] Max retries reached. Saving locally.");
                // Last resort: persist to PlayerPrefs so progress
                // survives the session even if cloud write fails
                FlushLocalBackup();
            }
        }
    }

    // ═══════════════════════════════════════════════════════
    //  OFFLINE BACKUP — PlayerPrefs safety net
    // ═══════════════════════════════════════════════════════

    private void FlushLocalBackup()
    {
        PlayerPrefs.SetInt(PP_KILLS  + "_hi", (int)(_pendingKills  >> 32));
        PlayerPrefs.SetInt(PP_KILLS  + "_lo", (int)(_pendingKills  & 0xFFFFFFFFL));
        PlayerPrefs.SetInt(PP_COINS  + "_hi", (int)(_pendingCoins  >> 32));
        PlayerPrefs.SetInt(PP_COINS  + "_lo", (int)(_pendingCoins  & 0xFFFFFFFFL));
        PlayerPrefs.SetInt(PP_XP,    _pendingSeasonXP);
        PlayerPrefs.SetInt(PP_RANK,  _pendingRank);
        PlayerPrefs.SetInt(PP_DIRTY, 1);
        PlayerPrefs.Save();
        Debug.Log("[Firebase] Progress saved locally as backup.");
    }

    private void RecoverLocalBackup()
    {
        if (PlayerPrefs.GetInt(PP_DIRTY, 0) == 0) return;

        long kills = ((long)PlayerPrefs.GetInt(PP_KILLS + "_hi") << 32)
                   | (uint)PlayerPrefs.GetInt(PP_KILLS + "_lo");
        long coins = ((long)PlayerPrefs.GetInt(PP_COINS + "_hi") << 32)
                   | (uint)PlayerPrefs.GetInt(PP_COINS + "_lo");
        int  xp    = PlayerPrefs.GetInt(PP_XP,   0);
        int  rank  = PlayerPrefs.GetInt(PP_RANK, 0);

        Debug.Log($"[Firebase] Recovering unsaved backup: kills={kills} coins={coins}");
        MarkDirty(kills, coins, xp, rank);
        // FlushToCloud will pick this up on the next tick
    }

    private void ClearLocalBackup()
    {
        PlayerPrefs.DeleteKey(PP_KILLS  + "_hi");
        PlayerPrefs.DeleteKey(PP_KILLS  + "_lo");
        PlayerPrefs.DeleteKey(PP_COINS  + "_hi");
        PlayerPrefs.DeleteKey(PP_COINS  + "_lo");
        PlayerPrefs.DeleteKey(PP_XP);
        PlayerPrefs.DeleteKey(PP_RANK);
        PlayerPrefs.SetInt(PP_DIRTY, 0);
        PlayerPrefs.Save();
    }

    // ── Dev utility ──────────────────────────────────────────
    [ContextMenu("Force Flush Now (DEBUG)")]
    public void DEV_ForceFlush() => FlushToCloud();
}
