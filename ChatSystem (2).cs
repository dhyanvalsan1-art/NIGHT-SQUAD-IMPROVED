using UnityEngine;
using Mirror;
using TMPro;
using System;
using System.Text;
using System.Collections.Generic;

// ============================================================
//  CHAT SYSTEM
//  Fixes : tier tag built client-side → spoofable by modded client,
//          chatDisplay.text += per message → heap alloc + GC
//          spike every line (15-30ms hitch on budget phones),
//          no message length cap → flood attack possible,
//          no send rate limit → spam possible,
//          no input sanitisation → TMPro tag injection possible,
//          DateTime.Now format differs across device locales,
//          chat stays open during emote / death.
// ============================================================

public class ChatSystem : NetworkBehaviour
{
    // ── UI ───────────────────────────────────────────────────
    [Header("UI")]
    public TMP_InputField  chatInput;
    public TextMeshProUGUI chatDisplay;
    public GameObject      chatPanel;

    // ── Tuning ───────────────────────────────────────────────
    [Header("Tuning")]
    [Tooltip("Maximum characters allowed per message")]
    public int   maxMessageLength = 120;

    [Tooltip("Minimum seconds between sends — prevents spam")]
    public float sendCooldown     = 1.5f;

    [Tooltip("Maximum lines kept before oldest are trimmed")]
    public int   maxLines         = 60;

    // ── Internal ─────────────────────────────────────────────
    private readonly StringBuilder _log = new();
    private int   _lineCount;
    private float _lastSend = -999f;
    private bool  _chatOpen;

    // ── Tier colour map (client display only — never sent over network) ──
    private static readonly Dictionary<string, string> TierColour = new()
    {
        { "Soldier_Tier", "#AAAAAA" },
        { "Dauphin_Tier", "#4FC3F7" },
        { "Lord_Tier",    "#FFD700" },
    };

    // ═══════════════════════════════════════════════════════
    //  LIFECYCLE
    // ═══════════════════════════════════════════════════════

    void Start()
    {
        chatPanel.SetActive(false);
        chatInput.onSubmit.AddListener(_ => SendChatMessage());
    }

    void OnDestroy()
    {
        chatInput.onSubmit.RemoveAllListeners();
    }

    // ═══════════════════════════════════════════════════════
    //  INPUT — local player only
    // ═══════════════════════════════════════════════════════

    void Update()
    {
        if (!isLocalPlayer) return;

        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.T))
        {
            if (_chatOpen && chatInput.isFocused)
                SendChatMessage();
            else
                ToggleChat(true);
        }

        if (Input.GetKeyDown(KeyCode.Escape) && _chatOpen)
            ToggleChat(false);
    }

    // ── Toggle chat panel ────────────────────────────────────
    public void ToggleChat(bool open)
    {
        _chatOpen = open;
        chatPanel.SetActive(open);
        if (open)  chatInput.ActivateInputField();
        else       chatInput.DeactivateInputField();
    }

    // ── Force-close from outside (emote / death / scene change) ─
    public void ForceClose() => ToggleChat(false);

    // ═══════════════════════════════════════════════════════
    //  SEND PATH
    // ═══════════════════════════════════════════════════════

    public void SendChatMessage()
    {
        string raw = chatInput.text.Trim();
        chatInput.text = string.Empty;

        if (string.IsNullOrWhiteSpace(raw)) return;

        // Rate limit — prevents spam flooding
        if (Time.time - _lastSend < sendCooldown) return;
        _lastSend = Time.time;

        // Length cap — truncate silently
        if (raw.Length > maxMessageLength)
            raw = raw.Substring(0, maxMessageLength);

        // Strip TMPro rich-text tags — prevents colour/size tag injection
        // that could be used to impersonate system messages
        string safe = StripRichText(raw);
        if (string.IsNullOrWhiteSpace(safe)) return;

        // Send ONLY the sanitised raw text — server builds full message
        // so the tier prefix cannot be forged by a modded client
        CmdSendMessage(safe);

        ToggleChat(false);
    }

    // ═══════════════════════════════════════════════════════
    //  NETWORK
    // ═══════════════════════════════════════════════════════

    [Command]
    void CmdSendMessage(string rawText)
    {
        // Tier is resolved SERVER-SIDE from authoritative MilestoneSystem
        // A modded client cannot inject a fake "[Lord]" prefix
        string tier      = GameManager.Instance?.milestones.GetRankName() ?? "Soldier_Tier";
        string sender    = gameObject.name;
        long   timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        RpcReceiveMessage(sender, tier, rawText, timestamp);
    }

    [ClientRpc]
    void RpcReceiveMessage(string senderName, string tier, string text, long utcSeconds)
    {
        // Format timestamp locally so each device shows its own timezone
        string time   = DateTimeOffset.FromUnixTimeSeconds(utcSeconds)
                            .LocalDateTime.ToString("HH:mm");

        string colour = TierColour.TryGetValue(tier, out var c) ? c : "#FFFFFF";
        string label  = tier.Replace("_Tier", "");
        string line   = $"\n<color=#666>[{time}]</color> " +
                        $"<color={colour}>[{label}]</color> " +
                        $"{senderName}: {text}";

        AppendLine(line);
    }

    // ═══════════════════════════════════════════════════════
    //  LOG MANAGEMENT — StringBuilder avoids per-message alloc
    // ═══════════════════════════════════════════════════════

    private void AppendLine(string line)
    {
        // Evict oldest line when cap reached
        if (_lineCount >= maxLines)
        {
            string s = _log.ToString();
            int cut  = s.IndexOf('\n', 1);
            if (cut >= 0) { _log.Remove(0, cut); _lineCount--; }
        }

        _log.Append(line);
        _lineCount++;

        // SetText avoids the extra string allocation that .text = causes
        chatDisplay.SetText(_log);
    }

    // ── Called by GameManager / TacticalComms for system messages ──
    public void PostSystemMessage(string message)
    {
        AppendLine($"\n<color=#FFA500>[SYSTEM] {message}</color>");
    }

    // ═══════════════════════════════════════════════════════
    //  SANITISATION
    // ═══════════════════════════════════════════════════════

    private static string StripRichText(string input)
    {
        var  sb  = new StringBuilder(input.Length);
        bool tag = false;
        foreach (char ch in input)
        {
            if (ch == '<') { tag = true;  continue; }
            if (ch == '>') { tag = false; continue; }
            if (!tag) sb.Append(ch);
        }
        return sb.ToString().Trim();
    }
}
