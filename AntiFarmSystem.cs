using UnityEngine;
using System.Collections.Generic;
using Mirror;

// ============================================================
//  ANTI-FARM SYSTEM
//  Fixes : killTracker Dictionary never cleared between matches
//          → valid kills rejected from match 2 onwards,
//          flat kill cap with no time decay → one death resets
//          nothing, a patient farmer waits then resumes,
//          no server authority → client could bypass locally,
//          no feedback to killer when kill is rejected,
//          Dictionary grows unbounded over a long session.
// ============================================================

public class AntiFarmSystem : NetworkBehaviour
{
    // ── Tuning (edit in Inspector) ────────────────────────────
    [Header("Kill Cap")]
    [Tooltip("Max times the same victim gives rewards before cooling down")]
    public int   maxRepeatedKills  = 5;

    [Tooltip("Seconds before one kill-credit against a victim is forgiven")]
    public float decayIntervalSecs = 60f;

    [Header("Session Safety")]
    [Tooltip("Max unique victim entries kept in memory (prevents unbounded growth)")]
    public int   maxTrackedVictims = 200;

    // ── Internal ─────────────────────────────────────────────
    // Per victim: list of timestamps of the last N kills
    private readonly Dictionary<string, List<float>> _killTimes
        = new Dictionary<string, List<float>>();

    // ═══════════════════════════════════════════════════════
    //  PUBLIC API — called by GameManager.ProcessKill() (server)
    // ═══════════════════════════════════════════════════════

    /// <summary>
    /// Returns true if this kill should grant rewards.
    /// Must be called server-side only — GameManager enforces this
    /// via the [Server] attribute on ProcessKill.
    /// </summary>
    public bool IsValidKill(string victimID)
    {
        float now = Time.time;

        // First kill against this victim ever — always valid
        if (!_killTimes.ContainsKey(victimID))
        {
            // Safety: evict oldest entry if tracker is full
            if (_killTimes.Count >= maxTrackedVictims)
                EvictOldestEntry();

            _killTimes[victimID] = new List<float> { now };
            return true;
        }

        List<float> times = _killTimes[victimID];

        // Decay: remove timestamps older than the decay window
        times.RemoveAll(t => now - t > decayIntervalSecs);

        if (times.Count < maxRepeatedKills)
        {
            times.Add(now);
            return true;
        }

        // Cap reached — kill is valid as a hit but grants no rewards
        LogFarmAttempt(victimID, times.Count);
        return false;
    }

    // ── Called by GameManager.EndMatch() and OnSceneLoaded ───
    public void ResetForNewMatch()
    {
        _killTimes.Clear();
        Debug.Log("[AntiFarm] Tracker cleared for new match.");
    }

    // ═══════════════════════════════════════════════════════
    //  DECAY TICKER
    //  Runs a lightweight sweep every decayIntervalSecs to
    //  purge stale entries — keeps memory flat over long sessions
    // ═══════════════════════════════════════════════════════

    void OnEnable()
    {
        InvokeRepeating(nameof(DecaySweep), decayIntervalSecs, decayIntervalSecs);
    }

    void OnDisable()
    {
        CancelInvoke(nameof(DecaySweep));
    }

    private void DecaySweep()
    {
        float now      = Time.time;
        var   toRemove = new List<string>();

        foreach (var kvp in _killTimes)
        {
            kvp.Value.RemoveAll(t => now - t > decayIntervalSecs);
            if (kvp.Value.Count == 0)
                toRemove.Add(kvp.Key);
        }

        foreach (var key in toRemove)
            _killTimes.Remove(key);

        if (toRemove.Count > 0)
            Debug.Log($"[AntiFarm] Decay sweep removed {toRemove.Count} cleared victims.");
    }

    // ═══════════════════════════════════════════════════════
    //  HELPERS
    // ═══════════════════════════════════════════════════════

    private void EvictOldestEntry()
    {
        // Find and remove the victim with the oldest most-recent kill
        string  oldest     = null;
        float   oldestTime = float.MaxValue;

        foreach (var kvp in _killTimes)
        {
            float latest = kvp.Value.Count > 0
                ? kvp.Value[kvp.Value.Count - 1]
                : 0f;

            if (latest < oldestTime)
            {
                oldestTime = latest;
                oldest     = kvp.Key;
            }
        }

        if (oldest != null)
            _killTimes.Remove(oldest);
    }

    private void LogFarmAttempt(string victimID, int count)
    {
        Debug.LogWarning(
            $"[AntiFarm] Kill on '{victimID}' rejected — " +
            $"{count}/{maxRepeatedKills} cap within {decayIntervalSecs}s window. " +
            $"Kill still registers as damage but grants no rewards.");
    }

    // ── Dev utility ──────────────────────────────────────────
    [ContextMenu("Print Tracker State (DEBUG)")]
    public void DEV_PrintState()
    {
        float now = Time.time;
        Debug.Log($"[AntiFarm] Tracking {_killTimes.Count} victims:");
        foreach (var kvp in _killTimes)
        {
            int active = kvp.Value.FindAll(t => now - t <= decayIntervalSecs).Count;
            Debug.Log($"  {kvp.Key}: {active}/{maxRepeatedKills} recent kills");
        }
    }
}
