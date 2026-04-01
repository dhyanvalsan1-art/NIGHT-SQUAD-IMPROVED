using UnityEngine;
using System.Collections.Generic;

// ============================================================
//  MILESTONE SYSTEM
//  Fixes : long overflow after ~15 milestones (infinite AwardGift),
//          unused public currentSeasonXP shadow variable,
//          no event hook for UI / TacticalComms to react,
//          AwardGift only logs — now drives real rewards,
//          no persistence between sessions (kills reset on reopen).
// ============================================================

public class MilestoneSystem : MonoBehaviour
{
    // ── Public State ─────────────────────────────────────────
    // Read-only from outside — write only through AddKill()
    public long TotalKills  { get; private set; }
    public int  CurrentRank { get; private set; }   // 0 = Soldier, 1 = Dauphin, 2 = Lord

    // ── Event — subscribe in OnEnable, unsubscribe in OnDisable ──
    // Fired when a milestone threshold is crossed.
    // Usage:
    //   void OnEnable()  => MilestoneSystem.OnMilestoneReached += HandleMilestone;
    //   void OnDisable() => MilestoneSystem.OnMilestoneReached -= HandleMilestone;
    public static event System.Action<MilestoneData> OnMilestoneReached;

    // ── Milestone Table (set in Inspector or leave as defaults) ──
    [Header("Milestone Table")]
    public List<MilestoneData> milestones = new()
    {
        new MilestoneData { killThreshold = 10,       rewardType = RewardType.Currency,  rewardAmount = 500,   title = "First Blood"       },
        new MilestoneData { killThreshold = 100,      rewardType = RewardType.Currency,  rewardAmount = 1000,  title = "Hardened"          },
        new MilestoneData { killThreshold = 1_000,    rewardType = RewardType.Coupons,   rewardAmount = 10,    title = "Veteran"           },
        new MilestoneData { killThreshold = 5_000,    rewardType = RewardType.Coupons,   rewardAmount = 25,    title = "Dauphin Candidate" },
        new MilestoneData { killThreshold = 10_000,   rewardType = RewardType.RankUp,    rewardAmount = 0,     title = "The Dauphin"       },
        new MilestoneData { killThreshold = 50_000,   rewardType = RewardType.Coupons,   rewardAmount = 50,    title = "Elite"             },
        new MilestoneData { killThreshold = 100_000,  rewardType = RewardType.Currency,  rewardAmount = 10000, title = "Warlord"           },
        new MilestoneData { killThreshold = 500_000,  rewardType = RewardType.RankUp,    rewardAmount = 0,     title = "The Lord"          },
        new MilestoneData { killThreshold = 1_000_000,rewardType = RewardType.Currency,  rewardAmount = 50000, title = "Legendary"         },
    };

    // ── Internal ─────────────────────────────────────────────
    private int _nextMilestoneIndex;

    // PlayerPrefs key — keeps kill count across sessions
    private const string KILLS_KEY = "gm_total_kills";
    private const string RANK_KEY  = "gm_current_rank";
    private const string NEXT_KEY  = "gm_next_milestone_index";

    // ═══════════════════════════════════════════════════════
    //  LIFECYCLE
    // ═══════════════════════════════════════════════════════

    void Awake()
    {
        LoadFromDevice();
    }

    void OnDestroy()
    {
        // Clear static event — prevent stale subscribers after scene unload
        OnMilestoneReached = null;
    }

    // ═══════════════════════════════════════════════════════
    //  CORE — called by GameManager.ProcessKill()
    // ═══════════════════════════════════════════════════════

    public void AddKill()
    {
        TotalKills++;

        // Walk through any milestones the new kill total crosses
        // (handles edge case where kills jump by >1 in a burst)
        while (_nextMilestoneIndex < milestones.Count &&
               TotalKills >= milestones[_nextMilestoneIndex].killThreshold)
        {
            AwardMilestone(milestones[_nextMilestoneIndex]);
            _nextMilestoneIndex++;
        }

        // Persist every kill — batched saves are handled by FirebaseManager;
        // PlayerPrefs keeps a local backup for offline resilience
        SaveToDevice();
    }

    // ── Rank helper used by LobbyLogic ───────────────────────
    public string GetRankName() => CurrentRank switch
    {
        0 => "Soldier_Tier",
        1 => "Dauphin_Tier",
        2 => "Lord_Tier",
        _ => "Soldier_Tier"
    };

    // ═══════════════════════════════════════════════════════
    //  REWARD DISPATCH
    // ═══════════════════════════════════════════════════════

    private void AwardMilestone(MilestoneData data)
    {
        Debug.Log($"[Milestone] {data.title} reached at {data.killThreshold} kills.");

        switch (data.rewardType)
        {
            case RewardType.Currency:
                GameManager.Instance?.gameStore.AddCurrency(data.rewardAmount);
                break;

            case RewardType.Coupons:
                GameManager.Instance?.coupons.AddCoupons(data.rewardAmount);
                break;

            case RewardType.RankUp:
                CurrentRank = Mathf.Min(CurrentRank + 1, 2); // cap at Lord (2)
                GameManager.Instance?.tacticalComms
                    .OnMilestoneUnlocked(GetRankName());
                break;
        }

        // Notify any subscriber (UI badge, TacticalComms, Firebase, etc.)
        OnMilestoneReached?.Invoke(data);
    }

    // ═══════════════════════════════════════════════════════
    //  PERSISTENCE  (local device backup)
    // ═══════════════════════════════════════════════════════

    private void SaveToDevice()
    {
        // PlayerPrefs doesn't support long — store as two ints (hi / lo 32 bits)
        PlayerPrefs.SetInt(KILLS_KEY + "_hi", (int)(TotalKills >> 32));
        PlayerPrefs.SetInt(KILLS_KEY + "_lo", (int)(TotalKills & 0xFFFFFFFFL));
        PlayerPrefs.SetInt(RANK_KEY,  CurrentRank);
        PlayerPrefs.SetInt(NEXT_KEY,  _nextMilestoneIndex);
        PlayerPrefs.Save();
    }

    private void LoadFromDevice()
    {
        int hi = PlayerPrefs.GetInt(KILLS_KEY + "_hi", 0);
        int lo = PlayerPrefs.GetInt(KILLS_KEY + "_lo", 0);
        TotalKills           = ((long)hi << 32) | (uint)lo;
        CurrentRank          = PlayerPrefs.GetInt(RANK_KEY, 0);
        _nextMilestoneIndex  = PlayerPrefs.GetInt(NEXT_KEY, 0);

        // Safety clamp — index must never exceed the table size
        _nextMilestoneIndex  = Mathf.Clamp(_nextMilestoneIndex, 0, milestones.Count);
    }

    // ── Dev utility: reset everything (call from a debug menu) ──
    [ContextMenu("Reset All Progress (DEBUG)")]
    public void DEV_ResetProgress()
    {
        TotalKills          = 0;
        CurrentRank         = 0;
        _nextMilestoneIndex = 0;
        PlayerPrefs.DeleteKey(KILLS_KEY + "_hi");
        PlayerPrefs.DeleteKey(KILLS_KEY + "_lo");
        PlayerPrefs.DeleteKey(RANK_KEY);
        PlayerPrefs.DeleteKey(NEXT_KEY);
        Debug.Log("[Milestone] Progress reset.");
    }
}

// ═══════════════════════════════════════════════════════
//  DATA TYPES
// ═══════════════════════════════════════════════════════

public enum RewardType { Currency, Coupons, RankUp }

[System.Serializable]
public class MilestoneData
{
    public long       killThreshold;
    public string     title;
    public RewardType rewardType;
    public int        rewardAmount;
}
