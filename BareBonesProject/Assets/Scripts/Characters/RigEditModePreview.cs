using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Animations.Rigging;
using UnityEngine.Playables;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

/// <summary>
/// Evaluates the pose clip and the Animation Rigging constraints live in Edit mode,
/// so moving IK / look-at targets updates the character immediately.
/// Sampling goes through AnimationMode, so the previewed pose is never saved into the scene.
/// Does nothing in Play mode (the Animator and RigBuilder run normally there).
/// </summary>
[ExecuteAlways, RequireComponent(typeof(RigBuilder))]
public class RigEditModePreview : MonoBehaviour
{
#if UNITY_EDITOR
    [Tooltip("Evaluate the rig live in Edit mode.")]
    [SerializeField] bool livePreview = true;

    [Tooltip("Base pose to preview under the rig. Leave empty to use the Animator controller's first clip.")]
    [SerializeField] AnimationClip poseClip;

    [Tooltip("Time in the pose clip to sample.")]
    [SerializeField, Min(0f)] float clipTime;

    PlayableGraph graph;
    RigBuilder rigBuilder;
    AnimationModeDriver driver;
    bool running;

    void OnEnable()
    {
        if (Application.isPlaying) return;
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        EditorSceneManager.sceneSaving += OnSceneSaving;
        AssemblyReloadEvents.beforeAssemblyReload += StopPreview;
    }

    void OnDisable()
    {
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorSceneManager.sceneSaving -= OnSceneSaving;
        AssemblyReloadEvents.beforeAssemblyReload -= StopPreview;
        StopPreview();
        if (driver != null) DestroyImmediate(driver);
    }

    void OnValidate()
    {
        if (!livePreview) StopPreview();
    }

    void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.ExitingEditMode) StopPreview();
    }

    // Restore the real transforms before saving; the preview restarts on the next editor tick.
    void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path) => StopPreview();

    void Tick()
    {
        if (this == null || Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode
            || EditorApplication.isCompiling)
            return;

        if (!running)
        {
            if (livePreview && isActiveAndEnabled) StartPreview();
            return;
        }

        if (!AnimationMode.InAnimationMode(driver))
        {
            // Something else (e.g. the Animation window) took over AnimationMode.
            StopPreview();
            return;
        }

        rigBuilder.UpdatePreviewGraph(graph);
        AnimationMode.BeginSampling();
        AnimationMode.SamplePlayableGraph(graph, 0, clipTime);
        AnimationMode.EndSampling();
        SceneView.RepaintAll();
    }

    void StartPreview()
    {
        rigBuilder = GetComponent<RigBuilder>();
        var animator = GetComponent<Animator>();
        if (rigBuilder == null || animator == null) return;
        if (AnimationMode.InAnimationMode()) return; // don't fight the Animation window / Timeline

        var clip = poseClip;
        if (clip == null && animator.runtimeAnimatorController != null
            && animator.runtimeAnimatorController.animationClips.Length > 0)
            clip = animator.runtimeAnimatorController.animationClips[0];

        if (driver == null)
        {
            driver = ScriptableObject.CreateInstance<AnimationModeDriver>();
            driver.name = "RigEditModePreview";
            driver.hideFlags = HideFlags.HideAndDontSave;
        }

        AnimationMode.StartAnimationMode(driver);
        rigBuilder.StartPreview();

        graph = PlayableGraph.Create("RigEditModePreview");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);

        Playable input = clip != null
            ? AnimationClipPlayable.Create(graph, clip)
            : AnimationMixerPlayable.Create(graph);
        if (input.IsPlayableOfType<AnimationClipPlayable>())
            ((AnimationClipPlayable)input).SetApplyFootIK(false);

        var output = AnimationPlayableOutput.Create(graph, "RigEditModePreview", animator);
        output.SetSourcePlayable(rigBuilder.BuildPreviewGraph(graph, input));

        running = true;
    }

    void StopPreview()
    {
        if (graph.IsValid()) graph.Destroy();
        if (running && rigBuilder != null) rigBuilder.StopPreview();
        if (driver != null && AnimationMode.InAnimationMode(driver)) AnimationMode.StopAnimationMode(driver);
        running = false;
    }
#endif
}
