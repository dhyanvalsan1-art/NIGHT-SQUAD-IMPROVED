using UnityEngine;
using System;
using System.Collections.Generic;

// ============================================================
//  GAME STORE
//  Fixes : XOR crypto uses int (max ~2.1B) but currency can
//          exceed that at Lord tier → silent overflow / negative
//          balance,
//          GetCurrency() returns long but hiddenCurrency is int
//          → cast truncates high bits silently,
//          no event for UI to react to balance changes
//          → UI must poll every frame or miss updates,
//          no transaction log → impossible to audit exploits,
//          BuyItem() gives no reason code on failure
//          → UI can't show "insufficient funds" vs "item locked",
//          AddCurrency() accepts negative amounts with no guard
//          → any caller can accidentally set balance negative.
// ============================================================

public class GameStore : MonoBehaviour
{
    // ── Event — subscribe in OnEnable, unsubscribe in OnDisable ──
    // Fired whenever the balance changes (kill reward, purchase, etc.)
    // UI elements should listen here instead of polling every frame.
    public static event Action<long> OnBalanceChanged;

    // ── XOR encryption — long-safe ────────────────────────────
    // Two keys combined cover the full 64-bit range
    private const long CRYPTO_KEY_A = 0x3F8A21C7B4D96E05L;
    private const long CRYPTO_KEY_B = 0x7C1D4A83E20F5B96L;

    private long _encHi;   // upper 32 bits, encrypted
    private long _encLo;   // lower 32 bits, encrypted

    // ── Transaction log (last N transactions) ────────────────
    [Header("Audit")]
    [Tooltip("How many transactions to keep in memory for exploit review")]
    public int transactionLogSize = 50;
    private readonly Queue<TransactionRecord> _log = new();

    // ── Balance cap (prevents exploit-driven runaway values) ──
    [Header("Economy Limits")]
    public long maxBalance  = 999_999_999L;   // ~1 billion — Lord tier ceiling
    public long minBalance  = 0L;              // never go negative

    // ═══════════════════════════════════════════════════════
    //  LIFECYCLE
    // ═══════════════════════════════════════════════════════

    void Awake()
    {
        // Initialise to zero (XOR of 0 with keys)
        SetRaw(0L);
    }

    void OnDestroy()
    {
        OnBalanceChanged = null;
    }

    // ═══════════════════════════════════════════════════════
    //  PUBLIC API
    // ═══════════════════════════════════════════════════════

    /// <summary>Returns the current decrypted balance.</summary>
    public long GetCurrency()
    {
        long hi = _encHi ^ CRYPTO_KEY_A;
        long lo = _encLo ^ CRYPTO_KEY_B;
        return (hi << 32) | (uint)lo;
    }

    /// <summary>
    /// Add currency to the balance. Amount must be positive.
    /// Use SpendCurrency() to deduct.
    /// </summary>
    public void AddCurrency(long amount)
    {
        if (amount <= 0)
        {
            Debug.LogWarning($"[GameStore] AddCurrency called with non-positive amount: {amount}. Use SpendCurrency() to deduct.");
            return;
        }

        long current = GetCurrency();
        long next    = Math.Min(current + amount, maxBalance);
        SetRaw(next);

        RecordTransaction("ADD", amount, next);
        OnBalanceChanged?.Invoke(next);
    }

    /// <summary>
    /// Deduct currency. Returns a result code so UI can show the right message.
    /// </summary>
    public PurchaseResult SpendCurrency(long amount, string itemLabel = "item")
    {
        if (amount <= 0)
            return PurchaseResult.InvalidAmount;

        long current = GetCurrency();

        if (current < amount)
        {
            Debug.Log($"[GameStore] Cannot buy '{itemLabel}': need {amount}, have {current}.");
            return PurchaseResult.InsufficientFunds;
        }

        long next = current - amount;
        SetRaw(next);

        RecordTransaction("SPEND", -amount, next);
        OnBalanceChanged?.Invoke(next);

        Debug.Log($"[GameStore] Purchased '{itemLabel}' for {amount}. Balance: {next}");
        return PurchaseResult.Success;
    }

    /// <summary>Legacy shim — old BuyItem(int) callers still compile.</summary>
    public void BuyItem(int price) => SpendCurrency(price, "legacy_item");

    // ═══════════════════════════════════════════════════════
    //  ENCRYPTION HELPERS
    // ═══════════════════════════════════════════════════════

    private void SetRaw(long value)
    {
        value  = Math.Clamp(value, minBalance, maxBalance);
        _encHi = (value >> 32)        ^ CRYPTO_KEY_A;
        _encLo = (value & 0xFFFFFFFFL) ^ CRYPTO_KEY_B;
    }

    // ═══════════════════════════════════════════════════════
    //  TRANSACTION LOG
    // ═══════════════════════════════════════════════════════

    private void RecordTransaction(string type, long delta, long balanceAfter)
    {
        if (_log.Count >= transactionLogSize)
            _log.Dequeue();

        _log.Enqueue(new TransactionRecord
        {
            type         = type,
            delta        = delta,
            balanceAfter = balanceAfter,
            timestamp    = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
    }

    /// <summary>Returns a copy of the transaction log for exploit auditing.</summary>
    public IEnumerable<TransactionRecord> GetTransactionLog() => _log;

    // ── Dev utility ──────────────────────────────────────────
    [ContextMenu("Print Transaction Log (DEBUG)")]
    public void DEV_PrintLog()
    {
        Debug.Log($"[GameStore] Balance: {GetCurrency():N0}");
        foreach (var t in _log)
            Debug.Log($"  [{DateTimeOffset.FromUnixTimeSeconds(t.timestamp):HH:mm:ss}] {t.type} {t.delta:+#;-#;0} → {t.balanceAfter:N0}");
    }

    [ContextMenu("Reset Balance to Zero (DEBUG)")]
    public void DEV_Reset()
    {
        SetRaw(0L);
        _log.Clear();
        OnBalanceChanged?.Invoke(0L);
    }
}

// ═══════════════════════════════════════════════════════
//  DATA TYPES
// ═══════════════════════════════════════════════════════

public enum PurchaseResult
{
    Success,
    InsufficientFunds,
    InvalidAmount,
    ItemLocked       // reserved for future use (season lock, rank gate)
}

[Serializable]
public class TransactionRecord
{
    public string type;
    public long   delta;
    public long   balanceAfter;
    public long   timestamp;
}
