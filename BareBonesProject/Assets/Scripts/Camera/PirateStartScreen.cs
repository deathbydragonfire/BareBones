using DicePoker.Unity;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

/// <summary>
/// The start screen: the game opens already framed on the pirate (skeleton), with the title and a Start button.
/// Nothing moves to him: the pirate camera is live from the first frame, and the Main Camera itself sits at the
/// pirate pose in the scene.
///
/// While the start screen shows, the pirate camera outranks the gameplay cameras (Wide / Opponent / TableTop), so
/// the table's own camera choices can't pull the view away. Clicking Start hides the overlay, lets the pirate camera
/// drop below the gameplay cameras so the brain blends to the table view. Once the blend has finished and a short
/// beat has passed, it shows the Dice Poker HUD and starts the match, which rolls the first hand.
///
/// While the start screen shows, the pirate's look-at IK target ("Look Target") sits on the pirate camera, so he
/// looks straight into the start view from frame 1. On Start it goes back to its gameplay spot.
///
/// To tweak the framing, move / rotate "CM Pirate Start" under Camera Rig (and its Lens Field Of View).
/// </summary>
[DefaultExecutionOrder(-1000)]
public class PirateStartScreen : MonoBehaviour
{
    [Tooltip("The Cinemachine camera framed on the pirate. Move it in the Scene view to change the start framing.")]
    [SerializeField] CinemachineCamera pirateCamera;
    [SerializeField] CameraViewController cameraViews;
    [SerializeField] string title = "Bare Bones";
    [Tooltip("Seconds for the blend from the pirate to the table after Start is clicked.")]
    [SerializeField] float transitionSeconds = 1.2f;
    [Tooltip("Seconds to pause on the table view after the camera blend finishes, before the HUD shows and the first roll.")]
    [SerializeField] float postBlendPauseSeconds = 0.5f;

    [Header("Pirate look-at")]
    [Tooltip("The pirate's look-at IK target. Empty = Skeleton/IK Rig/Head Look/Look Target.")]
    [SerializeField] Transform pirateLookTarget;
    [Tooltip("While the start screen shows, put the look target on the pirate camera so he looks into it.")]
    [SerializeField] bool lookAtStartCamera = true;

    const int StartPriority = 100;

    DicePokerGame game;
    GameObject overlay;
    CinemachineBrain brain;
    CinemachineBlendDefinition previousBlend;
    bool blendOverridden;
    bool started;
    bool hudHidden;
    float blendRestoreAt = -1f;
    bool pendingStartMatch;
    bool waitingToStart;
    Transform lookOriginalParent;
    Vector3 lookOriginalLocalPos;
    Quaternion lookOriginalLocalRot;
    bool lookMoved;

    public bool Started => started;

    void Awake()
    {
        if (cameraViews == null) cameraViews = FindAnyObjectByType<CameraViewController>();
        if (pirateCamera == null)
        {
            var t = transform.Find("CM Pirate Start");
            if (t == null && cameraViews != null) t = cameraViews.transform.Find("CM Pirate Start");
            if (t != null) pirateCamera = t.GetComponent<CinemachineCamera>();
        }
        var cam = Camera.main;
        if (cam != null) brain = cam.GetComponent<CinemachineBrain>();

        if (pirateCamera != null)
        {
            pirateCamera.Priority.Value = StartPriority;
            // Put the real camera exactly at the pirate pose right away, so frame 1 is already on him.
            if (cam != null)
            {
                cam.transform.SetPositionAndRotation(pirateCamera.transform.position, pirateCamera.transform.rotation);
                cam.fieldOfView = pirateCamera.Lens.FieldOfView;
            }
        }
        FindLookTarget();
        AimLookAtStartCamera();
        BuildOverlay();
    }

    void FindLookTarget()
    {
        if (pirateLookTarget == null)
        {
            var sk = GameObject.Find("Skeleton");
            if (sk != null) pirateLookTarget = sk.transform.Find("IK Rig/Head Look/Look Target");
        }
        if (pirateLookTarget != null && lookOriginalParent == null)
        {
            lookOriginalParent = pirateLookTarget.parent;
            lookOriginalLocalPos = pirateLookTarget.localPosition;
            lookOriginalLocalRot = pirateLookTarget.localRotation;
        }
    }

    void AimLookAtStartCamera()
    {
        if (!lookAtStartCamera || pirateLookTarget == null || pirateCamera == null) return;
        pirateLookTarget.position = pirateCamera.transform.position;
        lookMoved = true;
    }

    void RestoreLookTarget()
    {
        if (!lookMoved || pirateLookTarget == null) return;
        if (pirateLookTarget.parent == lookOriginalParent)
        {
            pirateLookTarget.localPosition = lookOriginalLocalPos;
            pirateLookTarget.localRotation = lookOriginalLocalRot;
        }
        lookMoved = false;
    }

    void LateUpdate()
    {
        // Follow the pirate camera in case it is moved, until Start is clicked.
        if (!started) AimLookAtStartCamera();
    }

    void Update()
    {
        if (!started)
        {
            if (game == null) game = FindAnyObjectByType<DicePokerGame>();
            // Keep the in-game HUD (its own Start bar) hidden while the start screen is up.
            var hud = FindHudCanvas();
            if (hud != null && hud.activeSelf) { hud.SetActive(false); hudHidden = true; }
            // If something else started the match, leave the start screen too.
            if (game != null && game.HasStarted) BeginTransition(false);
        }
        else if (blendRestoreAt > 0f && Time.unscaledTime >= blendRestoreAt)
        {
            RestoreBlend();
        }
    }

    System.Collections.IEnumerator StartMatchAfterBlend()
    {
        // Let the brain pick up the priority change and begin the blend.
        yield return null;
        yield return null;
        float timeout = Time.unscaledTime + transitionSeconds + 2f;
        if (brain != null)
        {
            while (brain.IsBlending && Time.unscaledTime < timeout) yield return null;
        }
        else
        {
            yield return new WaitForSecondsRealtime(transitionSeconds);
        }
        RestoreBlend();
        if (postBlendPauseSeconds > 0f) yield return new WaitForSecondsRealtime(postBlendPauseSeconds);

        waitingToStart = false;
        var hud = FindHudCanvas();
        if (hud != null) hud.SetActive(true);
        hudHidden = false;

        if (game == null) game = FindAnyObjectByType<DicePokerGame>();
        // StartNewGame deals the first hand, and the table throws the first roll when it sees it.
        if (pendingStartMatch && game != null && !game.HasStarted) game.StartNewGame();
    }

    static GameObject FindHudCanvas()
    {
        var hud = FindAnyObjectByType<DicePokerHud>();
        if (hud == null) return null;
        var t = hud.transform.Find("Dice Poker HUD");
        return t != null ? t.gameObject : null;
    }

    public void OnStartClicked()
    {
        if (started) return;
        BeginTransition(true);
    }

    void BeginTransition(bool startMatch)
    {
        started = true;
        pendingStartMatch = startMatch;
        waitingToStart = true;
        if (overlay != null) overlay.SetActive(false);
        RestoreLookTarget();

        if (brain != null)
        {
            previousBlend = brain.DefaultBlend;
            brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, transitionSeconds);
            blendOverridden = true;
            blendRestoreAt = Time.unscaledTime + transitionSeconds + 0.1f;
        }
        if (pirateCamera != null) pirateCamera.Priority.Value = -100;

        // HUD stays hidden and the match waits until the blend is done and the beat has passed.
        StartCoroutine(StartMatchAfterBlend());
    }

    void RestoreBlend()
    {
        blendRestoreAt = -1f;
        if (blendOverridden && brain != null) brain.DefaultBlend = previousBlend;
        blendOverridden = false;
    }

    void OnDisable()
    {
        RestoreBlend();
        RestoreLookTarget();
        if (waitingToStart)
        {
            waitingToStart = false;
            var h = FindHudCanvas();
            if (h != null) h.SetActive(true);
        }
        if (hudHidden)
        {
            var hud = FindHudCanvas();
            if (hud != null) hud.SetActive(true);
        }
    }

    // ---------------------------------------------------------------- UI (same look as DicePokerHud)

    void BuildOverlay()
    {
        EnsureEventSystem();
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var textColor = new Color(0.96f, 0.91f, 0.80f, 1f);
        var accent = new Color(0.78f, 0.58f, 0.22f, 1f);
        var panel = new Color(0.07f, 0.05f, 0.04f, 0.82f);

        overlay = new GameObject("Start Screen", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        overlay.transform.SetParent(transform, false);
        var canvas = overlay.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 20;
        var scaler = overlay.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        var root = (RectTransform)overlay.transform;

        // Title, top centre, above the pirate's hat.
        var titleText = MakeText(root, "Title", font, title, 96, textColor, FontStyle.Bold);
        var tr = titleText.rectTransform;
        tr.anchorMin = tr.anchorMax = new Vector2(0.5f, 1f);
        tr.pivot = new Vector2(0.5f, 1f);
        tr.anchoredPosition = new Vector2(0f, -36f);
        tr.sizeDelta = new Vector2(1200f, 130f);
        var shadow = titleText.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.75f);
        shadow.effectDistance = new Vector2(4f, -4f);

        // Start button, bottom centre, in the HUD's start-bar style.
        var bar = new GameObject("Start bar", typeof(RectTransform), typeof(Image));
        bar.transform.SetParent(root, false);
        var br = (RectTransform)bar.transform;
        br.anchorMin = br.anchorMax = new Vector2(0.5f, 0f);
        br.pivot = new Vector2(0.5f, 0f);
        br.anchoredPosition = new Vector2(0f, 24f);
        br.sizeDelta = new Vector2(260f, 84f);
        bar.GetComponent<Image>().color = panel;

        var btnGo = new GameObject("Start button", typeof(RectTransform), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(br, false);
        var btr = (RectTransform)btnGo.transform;
        btr.anchorMin = Vector2.zero;
        btr.anchorMax = Vector2.one;
        btr.offsetMin = new Vector2(10f, 10f);
        btr.offsetMax = new Vector2(-10f, -10f);
        btnGo.GetComponent<Image>().color = Color.white;
        var button = btnGo.GetComponent<Button>();
        var colors = button.colors;
        colors.normalColor = accent;
        colors.highlightedColor = Color.Lerp(accent, Color.white, 0.25f);
        colors.pressedColor = Color.Lerp(accent, Color.black, 0.25f);
        colors.selectedColor = accent;
        button.colors = colors;
        button.onClick.AddListener(OnStartClicked);

        var label = MakeText(btr, "Label", font, "Start", 24, textColor, FontStyle.Bold);
        var lr = label.rectTransform;
        lr.anchorMin = Vector2.zero;
        lr.anchorMax = Vector2.one;
        lr.offsetMin = new Vector2(6f, 6f);
        lr.offsetMax = new Vector2(-6f, -6f);
    }

    static Text MakeText(RectTransform parent, string name, Font font, string text, int size, Color color, FontStyle style)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<Text>();
        t.font = font;
        t.fontSize = size;
        t.fontStyle = style;
        t.alignment = TextAnchor.MiddleCenter;
        t.color = color;
        t.text = text;
        t.raycastTarget = false;
        return t;
    }

    static void EnsureEventSystem()
    {
        if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;
        var go = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
        var module = go.AddComponent<InputSystemUIInputModule>();
        module.AssignDefaultActions();
#else
        go.AddComponent<StandaloneInputModule>();
#endif
    }
}
