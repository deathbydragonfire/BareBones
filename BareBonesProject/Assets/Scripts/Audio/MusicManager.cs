using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Loops the background music (Resources/Audio/Music) together with every ambient layer
/// (Resources/Audio/Ambience) on 2D AudioSources. Spawns itself on game start, so no scene
/// object or manual wiring is needed.
///
/// WebGL: browsers block autoplay until the first click/key press, so if playback hasn't
/// started, the first user interaction starts every track.
///
/// Usage:  MusicManager.SetVolume(0.5f);
///         MusicManager.Mute(true);
/// </summary>
public class MusicManager : MonoBehaviour
{
    const string MusicFolder = "Audio/Music";
    const string AmbienceFolder = "Audio/Ambience";

    static MusicManager instance;

    [Range(0f, 1f)] [SerializeField] float musicVolume = 0.25f;
    [Tooltip("Volume of each ambient layer.")]
    [Range(0f, 1f)] [SerializeField] float ambienceVolume = 0.30f;
    [SerializeField] bool muted;

    AudioSource musicSource;
    readonly List<AudioSource> ambienceSources = new List<AudioSource>();
    readonly List<AudioSource> allSources = new List<AudioSource>();
    bool unlocked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("MusicManager");
        DontDestroyOnLoad(go);
        go.AddComponent<MusicManager>();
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

        AudioClip music = null;
        var musicClips = Resources.LoadAll<AudioClip>(MusicFolder);
        if (musicClips != null && musicClips.Length > 0)
        {
            System.Array.Sort(musicClips, (a, b) => string.CompareOrdinal(a.name, b.name));
            music = musicClips[0];
        }
        if (music != null)
        {
            musicSource = CreateSource("Music", music);
        }
        else
        {
            Debug.LogWarning("[MusicManager] No music clip found in Resources/" + MusicFolder);
        }

        var ambience = Resources.LoadAll<AudioClip>(AmbienceFolder) ?? new AudioClip[0];
        System.Array.Sort(ambience, (a, b) => string.CompareOrdinal(a.name, b.name));
        foreach (var clip in ambience)
        {
            if (clip == null) continue;
            ambienceSources.Add(CreateSource("Ambience " + clip.name, clip));
        }

        ApplyVolumes();
        PlayAll();
    }

    AudioSource CreateSource(string label, AudioClip clip)
    {
        var child = new GameObject(label);
        child.transform.SetParent(transform, false);
        var src = child.AddComponent<AudioSource>();
        src.clip = clip;
        src.loop = true;
        src.playOnAwake = false;
        src.spatialBlend = 0f;
        src.dopplerLevel = 0f;
        allSources.Add(src);
        return src;
    }

    void Update()
    {
        if (unlocked) return;
        if (AllPlaying())
        {
            unlocked = true;
            return;
        }
        if (UserInteracted())
        {
            PlayAll();
            unlocked = true;
        }
    }

    bool AllPlaying()
    {
        if (allSources.Count == 0) return true;
        foreach (var s in allSources)
            if (s != null && s.clip != null && !s.isPlaying) return false;
        return true;
    }

    void PlayAll()
    {
        foreach (var s in allSources)
            if (s != null && s.clip != null && !s.isPlaying) s.Play();
    }

    static bool UserInteracted()
    {
#if ENABLE_INPUT_SYSTEM
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame))
            return true;
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null && kb.anyKey.wasPressedThisFrame) return true;
        var touch = UnityEngine.InputSystem.Touchscreen.current;
        if (touch != null && touch.primaryTouch.press.wasPressedThisFrame) return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.anyKeyDown || Input.GetMouseButtonDown(0)) return true;
#endif
        return false;
    }

    void ApplyVolumes()
    {
        if (musicSource != null)
        {
            musicSource.volume = musicVolume;
            musicSource.mute = muted;
        }
        foreach (var s in ambienceSources)
        {
            if (s == null) continue;
            s.volume = ambienceVolume;
            s.mute = muted;
        }
    }

    /// <summary>Master scale for music and ambience (0..1), multiplied onto their base volumes.</summary>
    public static void SetVolume(float volume)
    {
        if (instance == null) return;
        instance.masterScale = Mathf.Clamp01(volume);
        instance.ApplyMaster();
    }

    /// <summary>Mutes or unmutes music and all ambient layers.</summary>
    public static void Mute(bool mute)
    {
        if (instance == null) return;
        instance.muted = mute;
        instance.ApplyVolumes();
        instance.ApplyMaster();
    }

    float masterScale = 1f;

    void ApplyMaster()
    {
        if (musicSource != null) musicSource.volume = musicVolume * masterScale;
        foreach (var s in ambienceSources)
            if (s != null) s.volume = ambienceVolume * masterScale;
    }

    void OnValidate()
    {
        if (Application.isPlaying) { ApplyVolumes(); ApplyMaster(); }
    }
}
