using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Inspector-editable list of sound effects, grouped by event name ("Laugh", "PlayerWin", ...).
/// Lives at Resources/SfxLibrary so <see cref="SfxManager"/> can load it with no scene wiring.
/// </summary>
[CreateAssetMenu(menuName = "Bare Bones/SFX Library", fileName = "SfxLibrary")]
public class SfxLibrary : ScriptableObject
{
    public const string ResourcePath = "SfxLibrary";

    [Serializable]
    public class SfxEvent
    {
        [Tooltip("Name used in code: SfxManager.Play(\"Laugh\").")]
        public string eventName;
        [Tooltip("One clip is picked at random each time the event plays.")]
        public AudioClip[] clips;
        [Range(0f, 1f)] public float volume = 1f;
        [Tooltip("Random pitch per play (1 = normal). Keep the range subtle.")]
        public Vector2 pitchRange = new Vector2(0.95f, 1.05f);
        [Tooltip("Minimum seconds between plays of this event (stops double triggers).")]
        public float cooldown = 0.05f;

        [NonSerialized] public int lastClipIndex = -1;
        [NonSerialized] public float lastPlayTime = float.NegativeInfinity;
    }

    public List<SfxEvent> events = new List<SfxEvent>();

    public SfxEvent Find(string eventName)
    {
        if (string.IsNullOrEmpty(eventName)) return null;
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (e != null && string.Equals(e.eventName, eventName, StringComparison.OrdinalIgnoreCase)) return e;
        }
        return null;
    }

    /// <summary>Picks a random clip, never the same one twice in a row when there is more than one.</summary>
    public static AudioClip PickClip(SfxEvent e)
    {
        if (e == null || e.clips == null) return null;
        var valid = new List<int>();
        for (int i = 0; i < e.clips.Length; i++) if (e.clips[i] != null) valid.Add(i);
        if (valid.Count == 0) return null;
        if (valid.Count > 1) valid.Remove(e.lastClipIndex);
        int pick = valid[UnityEngine.Random.Range(0, valid.Count)];
        e.lastClipIndex = pick;
        return e.clips[pick];
    }
}
