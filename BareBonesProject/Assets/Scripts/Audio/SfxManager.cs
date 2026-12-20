using UnityEngine;

/// <summary>
/// Plays sound effects by event name from Resources/SfxLibrary (see <see cref="SfxLibrary"/>).
/// Spawns itself on game start, so no scene object or manual wiring is needed.
///
/// Usage:  SfxManager.Play("Laugh");
///         SfxManager.PlayAt("DiceRoll", transform.position);
/// </summary>
public class SfxManager : MonoBehaviour
{
    /// <summary>
    /// Raised when an event actually plays a clip: (eventName, the AudioSource used, the chosen clip).
    /// Note: PlayOneShot sounds can't be read back from the source, so use clip.length for timing.
    /// </summary>
    public static event System.Action<string, AudioSource, AudioClip> OnSfxPlayed;

    static SfxManager instance;
    static bool warnedMissingLibrary;
    static readonly System.Collections.Generic.HashSet<string> warnedEvents = new System.Collections.Generic.HashSet<string>();

    [SerializeField] SfxLibrary library;
    [Range(0f, 1f)] [SerializeField] float masterVolume = 1f;
    [Tooltip("Number of AudioSources so overlapping sounds can each have their own pitch.")]
    [SerializeField] int voices = 6;

    AudioSource[] sources;
    int nextSource;

    public static float MasterVolume
    {
        get { EnsureInstance(); return instance != null ? instance.masterVolume : 1f; }
        set { EnsureInstance(); if (instance != null) instance.masterVolume = Mathf.Clamp01(value); }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoSpawn() => EnsureInstance();

    /// <summary>Finds or creates the manager. Safe to call any time at runtime.</summary>
    public static void EnsureInstance()
    {
        if (instance != null || !Application.isPlaying) return;
        instance = FindAnyObjectByType<SfxManager>();
        if (instance == null)
        {
            var go = new GameObject("SFX Manager");
            instance = go.AddComponent<SfxManager>();
        }
        DontDestroyOnLoad(instance.gameObject);
    }

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);
        if (library == null) library = Resources.Load<SfxLibrary>(SfxLibrary.ResourcePath);
        if (library == null && !warnedMissingLibrary)
        {
            warnedMissingLibrary = true;
            Debug.LogWarning("SFX: Resources/" + SfxLibrary.ResourcePath + " not found; no sound effects will play.");
        }
        sources = new AudioSource[Mathf.Max(1, voices)];
        for (int i = 0; i < sources.Length; i++)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0f; // 2D: clearest and loudest for WebGL
            sources[i] = s;
        }
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    /// <summary>Plays a random clip of the named event (2D).</summary>
    public static void Play(string eventName) => PlayInternal(eventName, null);

    /// <summary>Plays a random clip of the named event at a world position (still 2D unless the sources are changed).</summary>
    public static void PlayAt(string eventName, Vector3 position) => PlayInternal(eventName, position);

    static void PlayInternal(string eventName, Vector3? position)
    {
        if (!Application.isPlaying) return;
        EnsureInstance();
        if (instance == null || instance.library == null) return;
        var e = instance.library.Find(eventName);
        if (e == null)
        {
            if (warnedEvents.Add(eventName ?? "")) Debug.LogWarning("SFX: no event named \"" + eventName + "\" in Resources/SfxLibrary.");
            return;
        }
        if (Time.unscaledTime - e.lastPlayTime < e.cooldown) return;
        var clip = SfxLibrary.PickClip(e);
        if (clip == null) return;
        e.lastPlayTime = Time.unscaledTime;

        var src = instance.sources[instance.nextSource];
        instance.nextSource = (instance.nextSource + 1) % instance.sources.Length;
        if (position.HasValue) src.transform.position = position.Value;
        src.pitch = Random.Range(Mathf.Min(e.pitchRange.x, e.pitchRange.y), Mathf.Max(e.pitchRange.x, e.pitchRange.y));
        src.PlayOneShot(clip, Mathf.Clamp01(e.volume) * instance.masterVolume);

        if (OnSfxPlayed != null) OnSfxPlayed(eventName, src, clip);
    }
}
