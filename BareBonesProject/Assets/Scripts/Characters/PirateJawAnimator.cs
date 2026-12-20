using UnityEngine;

/// <summary>
/// Moves the pirate's mouth while he makes a happy ("Laugh") or angry ("PlayerWin") noise.
/// Listens to <see cref="SfxManager.OnSfxPlayed"/> and drives the existing mouth slider
/// (<see cref="SkeletonJaw.open"/>, 0 = closed, 1 = fully open), so the jaw follows the rig's own setup.
/// Timing is procedural from the clip length (WebGL-safe, no audio output readback).
/// </summary>
[DefaultExecutionOrder(-50)] // set the slider before SkeletonJaw applies it in Update
public class PirateJawAnimator : MonoBehaviour
{
    [Tooltip("The mouth slider component. Found on this object or its children if left empty.")]
    [SerializeField] SkeletonJaw jaw;

    [Header("Events")]
    [SerializeField] string laughEvent = "Laugh";
    [SerializeField] string angryEvent = "PlayerWin";

    [Header("Laugh (happy)")]
    [Tooltip("How far the mouth opens on a laugh, as a share of the full jaw opening.")]
    [SerializeField, Range(0f, 1f)] float laughOpen = 0.7f;
    [Tooltip("Open/close bounces per second while laughing.")]
    [SerializeField] float laughCyclesPerSecond = 6f;

    [Header("Angry scream")]
    [Tooltip("How far the mouth opens on a scream, as a share of the full jaw opening.")]
    [SerializeField, Range(0f, 1f)] float angryOpen = 1f;
    [Tooltip("Jaw tremble cycles per second while the scream holds the mouth open.")]
    [SerializeField] float angryCyclesPerSecond = 3f;

    enum Mode { None, Laugh, Angry }

    Mode mode;
    float startTime;
    float duration;
    float closedValue;

    void Awake()
    {
        if (jaw == null) jaw = GetComponentInChildren<SkeletonJaw>(true);
        if (jaw == null) jaw = FindAnyObjectByType<SkeletonJaw>();
        if (jaw != null) closedValue = jaw.open;
    }

    void OnEnable() => SfxManager.OnSfxPlayed += OnSfxPlayed;

    void OnDisable()
    {
        SfxManager.OnSfxPlayed -= OnSfxPlayed;
        Stop();
    }

    void OnSfxPlayed(string eventName, AudioSource source, AudioClip clip)
    {
        if (jaw == null || clip == null) return;
        Mode next = eventName == laughEvent ? Mode.Laugh : eventName == angryEvent ? Mode.Angry : Mode.None;
        if (next == Mode.None) return;

        if (mode == Mode.None) closedValue = jaw.open;
        float pitch = source != null ? Mathf.Abs(source.pitch) : 1f;
        mode = next;
        startTime = Time.time;
        duration = Mathf.Max(0.1f, clip.length / Mathf.Max(0.01f, pitch));
    }

    void Update()
    {
        if (mode == Mode.None || jaw == null) return;

        float t = Time.time - startTime;
        if (t >= duration)
        {
            Stop();
            return;
        }

        float u = t / duration; // 0..1 through the clip
        float amount;
        if (mode == Mode.Laugh)
        {
            // Quick bounces that start and end closed, fading in and out at the clip edges.
            float bounce = 0.5f - 0.5f * Mathf.Cos(t * laughCyclesPerSecond * 2f * Mathf.PI);
            float edge = Mathf.Clamp01(Mathf.Min(u / 0.12f, (1f - u) / 0.18f));
            amount = laughOpen * bounce * Mathf.SmoothStep(0f, 1f, edge);
        }
        else
        {
            // Snap open, hold wide with a slight angry tremble, then close over the last part.
            float attack = Mathf.Clamp01(u / 0.1f);
            float release = Mathf.Clamp01((1f - u) / 0.25f);
            float tremble = 0.88f + 0.12f * Mathf.Sin(t * angryCyclesPerSecond * 2f * Mathf.PI);
            amount = angryOpen * Mathf.SmoothStep(0f, 1f, attack) * Mathf.SmoothStep(0f, 1f, release) * tremble;
        }

        jaw.open = Mathf.Clamp01(Mathf.Lerp(closedValue, 1f, amount));
    }

    void Stop()
    {
        if (mode != Mode.None && jaw != null) jaw.open = closedValue;
        mode = Mode.None;
    }
}
