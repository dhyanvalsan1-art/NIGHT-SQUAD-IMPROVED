using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;
using System.Collections.Generic;

// ============================================================
//  TACTICAL COMMS — Operator Feedback System
//  Fixes : no SendSystemMessage(), no OnEnable/OnDisable unsub,
//          direct GameManager reference (dead object on reload),
//          no message queue (rapid kills skip lines),
//          TypeMessage coroutine never cancelled on scene change.
// ============================================================

public class TacticalComms : MonoBehaviour
{
    // ── UI ───────────────────────────────────────────────────
    [Header("UI")]
    public TextMeshProUGUI commsText;
    public Animator        commsAnim;

    // ── Audio ────────────────────────────────────────────────
    [Header("Audio")]
    public AudioClip killConfirmedVO;
    public AudioClip milestoneReachedVO;
    public AudioClip couponEarnedVO;
    public AudioClip radioInClip;
    public AudioClip radioOutClip;
    private AudioSource _speaker;

    // ── Internal ─────────────────────────────────────────────
    private readonly Queue<(string text, AudioClip clip)> _queue = new();
    private Coroutine _typeRoutine;
    private Coroutine _radioRoutine;
    private bool _isBusy;

    // ═══════════════════════════════════════════════════════
    //  LIFECYCLE
    // ═══════════════════════════════════════════════════════

    void Awake()
    {
        _speaker = GetComponent<AudioSource>();
    }

    void OnEnable()
    {
        // Subscribe to the static KillEvent — safe pattern, auto-cleans on disable
        GameManager.KillEvent += OnKillEvent;
    }

    void OnDisable()
    {
        GameManager.KillEvent -= OnKillEvent;
    }

    void Start()
    {
        Enqueue("SYSTEM INITIALIZED: WELCOME, SOLDIER.", null);
    }

    void OnDestroy()
    {
        StopAllTypeRoutines();
    }

    // ═══════════════════════════════════════════════════════
    //  PUBLIC API  (called by GameManager TargetRpcs)
    // ═══════════════════════════════════════════════════════

    public void OnKillConfirmed(int streak)
    {
        if (streak % 5 == 0)
            Enqueue($"EYES ON TARGET. STREAK: {streak}", killConfirmedVO);
        else
            Enqueue("TARGET NEUTRALISED.", killConfirmedVO);
    }

    public void OnMilestoneUnlocked(string rank)
    {
        Enqueue($"PROTOCOL UPDATED: STATUS CHANGED TO {rank.ToUpper()}", milestoneReachedVO);
    }

    public void OnCouponReceived()
    {
        Enqueue("ENCRYPTED DATA DECODED: WEAPON COUPON SECURED.", couponEarnedVO);
    }

    // The method GameManager.cs now calls — was missing before
    public void SendSystemMessage(string message)
    {
        Enqueue(message, null);
    }

    // ═══════════════════════════════════════════════════════
    //  KILL EVENT SUBSCRIBER
    // ═══════════════════════════════════════════════════════

    private void OnKillEvent(string victimID, bool isHeadshot)
    {
        string line = isHeadshot
            ? $"HEADSHOT CONFIRMED — {victimID} ELIMINATED."
            : $"TARGET DOWN — {victimID} ELIMINATED.";
        Enqueue(line, killConfirmedVO);
    }

    // ═══════════════════════════════════════════════════════
    //  MESSAGE QUEUE  (prevents rapid kills from skipping lines)
    // ═══════════════════════════════════════════════════════

    private void Enqueue(string text, AudioClip clip)
    {
        _queue.Enqueue((text, clip));
        if (!_isBusy) StartCoroutine(DrainQueue());
    }

    private IEnumerator DrainQueue()
    {
        _isBusy = true;
        while (_queue.Count > 0)
        {
            var (text, clip) = _queue.Dequeue();
            yield return StartCoroutine(DisplayMessage(text, clip));
            yield return new WaitForSeconds(0.3f); // brief gap between lines
        }
        _isBusy = false;
    }

    // ═══════════════════════════════════════════════════════
    //  DISPLAY — radio squelch + typewriter effect
    // ═══════════════════════════════════════════════════════

    private IEnumerator DisplayMessage(string text, AudioClip clip)
    {
        // 1. Radio open squelch
        if (radioInClip != null)
        {
            _speaker.PlayOneShot(radioInClip);
            yield return new WaitForSeconds(radioInClip.length * 0.8f);
        }

        // 2. Play voice line if provided
        if (clip != null)
            _speaker.PlayOneShot(clip);

        // 3. Typewriter text — cancellable
        StopTypeRoutine();
        _typeRoutine = StartCoroutine(TypeMessage(text));
        yield return _typeRoutine;

        // 4. Radio close squelch
        if (radioOutClip != null)
        {
            _speaker.PlayOneShot(radioOutClip);
            yield return new WaitForSeconds(radioOutClip.length);
        }
    }

    private IEnumerator TypeMessage(string fullMessage)
    {
        if (commsAnim != null) commsAnim.SetTrigger("Pulse");
        commsText.text = "> ";
        foreach (char c in fullMessage)
        {
            commsText.text += c;
            yield return new WaitForSeconds(0.02f);
        }
        _typeRoutine = null;
    }

    // ── Boundary warning (called from trigger zone) ──────────
    public void WarnBoundaryExit()
    {
        Enqueue("WARNING: LEAVING MISSION AREA. RETURN IMMEDIATELY.", null);
    }

    // ═══════════════════════════════════════════════════════
    //  CLEANUP HELPERS
    // ═══════════════════════════════════════════════════════

    private void StopTypeRoutine()
    {
        if (_typeRoutine != null)
        {
            StopCoroutine(_typeRoutine);
            _typeRoutine = null;
        }
    }

    private void StopAllTypeRoutines()
    {
        StopAllCoroutines();
        _typeRoutine  = null;
        _radioRoutine = null;
        _isBusy       = false;
        _queue.Clear();
    }
}
