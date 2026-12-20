using DicePoker.Unity;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

/// <summary>
/// The start screen: the game opens already framed on the pirate (skeleton), with a Start button.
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
    GameObject rulesBox;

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
        if (rulesBox != null) rulesBox.SetActive(false);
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

    public void ToggleRules()
    {
        if (rulesBox != null) rulesBox.SetActive(!rulesBox.activeSelf);
    }

    public void CloseRules()
    {
        if (rulesBox != null) rulesBox.SetActive(false);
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

        // Start button, bottom centre, in the HUD's start-bar style.
        var bar = new GameObject("Start bar", typeof(RectTransform), typeof(Image));
        bar.transform.SetParent(root, false);
        var br = (RectTransform)bar.transform;
        br.anchorMin = br.anchorMax = new Vector2(0.5f, 0f);
        br.pivot = new Vector2(0.5f, 0f);
        br.anchoredPosition = new Vector2(0f, 24f);
        br.sizeDelta = new Vector2(510f, 84f);
        bar.GetComponent<Image>().color = panel;

        var btnGo = new GameObject("Start button", typeof(RectTransform), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(br, false);
        var btr = (RectTransform)btnGo.transform;
        btr.anchorMin = Vector2.zero;
        btr.anchorMax = new Vector2(0.5f, 1f);
        btr.offsetMin = new Vector2(10f, 10f);
        btr.offsetMax = new Vector2(-5f, -10f);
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

        // Rules button, right next to Start.
        var rulesColor = new Color(0.55f, 0.38f, 0.18f, 1f);
        var rulesGo = new GameObject("Rules button", typeof(RectTransform), typeof(Image), typeof(Button));
        rulesGo.transform.SetParent(br, false);
        var rbr = (RectTransform)rulesGo.transform;
        rbr.anchorMin = new Vector2(0.5f, 0f);
        rbr.anchorMax = Vector2.one;
        rbr.offsetMin = new Vector2(5f, 10f);
        rbr.offsetMax = new Vector2(-10f, -10f);
        rulesGo.GetComponent<Image>().color = Color.white;
        var rulesButton = rulesGo.GetComponent<Button>();
        var rc = rulesButton.colors;
        rc.normalColor = rulesColor;
        rc.highlightedColor = Color.Lerp(rulesColor, Color.white, 0.25f);
        rc.pressedColor = Color.Lerp(rulesColor, Color.black, 0.25f);
        rc.selectedColor = rulesColor;
        rulesButton.colors = rc;
        rulesButton.onClick.AddListener(ToggleRules);
        var rulesLabel = MakeText(rbr, "Label", font, "Rules", 24, textColor, FontStyle.Bold);
        var rlr = rulesLabel.rectTransform;
        rlr.anchorMin = Vector2.zero;
        rlr.anchorMax = Vector2.one;
        rlr.offsetMin = new Vector2(6f, 6f);
        rlr.offsetMax = new Vector2(-6f, -6f);

        BuildRulesBox(root, font, textColor, rulesColor);
    }

    // Rules popup: a side panel on the right, clear of the pirate (face centre, hat and shoulders sit within x 0.41-0.63).
    // Written like a printed dice-game rulebook: centered header, short sections, no numbered lists.
    void BuildRulesBox(RectTransform root, Font font, Color textColor, Color buttonColor)
    {
        var gold = new Color(0.86f, 0.68f, 0.32f, 1f);
        var rule = new Color(0.78f, 0.58f, 0.22f, 0.55f);

        rulesBox = new GameObject("Rules box", typeof(RectTransform), typeof(Image));
        rulesBox.transform.SetParent(root, false);
        var box = (RectTransform)rulesBox.transform;
        box.anchorMin = box.anchorMax = new Vector2(1f, 0.5f);
        box.pivot = new Vector2(1f, 0.5f);
        box.anchoredPosition = new Vector2(-40f, 10f);
        box.sizeDelta = new Vector2(600f, 800f);
        rulesBox.GetComponent<Image>().color = new Color(0.07f, 0.05f, 0.04f, 0.92f);

        var col = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup));
        col.transform.SetParent(box, false);
        var colRect = (RectTransform)col.transform;
        colRect.anchorMin = Vector2.zero;
        colRect.anchorMax = Vector2.one;
        colRect.offsetMin = Vector2.zero;
        colRect.offsetMax = Vector2.zero;
        var vlg = col.GetComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(34, 34, 26, 22);
        vlg.spacing = 6f;
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        var c = colRect;

        // Centered header with a thin gold rule beneath.
        var header = MakeText(c, "Header", font, "HOW TO PLAY", 30, gold, FontStyle.Bold);
        Pref(header.gameObject, 44f);
        Divider(c, rule, 2f);
        Spacer(c, 4f);

        SectionHeader(c, font, "PLAYING A HAND", gold);
        Step(c, font, "Ante.", "One player puts in 2 coins, the other 5. The blinds switch each hand.", gold, textColor);
        Step(c, font, "Roll.", "Both players roll five dice. The pirate's dice stay hidden.", gold, textColor);
        Step(c, font, "First bet.", "Check or bet when nothing is owed; otherwise call, raise, or fold.", gold, textColor);
        Step(c, font, "Reroll.", "Click the dice you wish to keep, then press Reroll to roll the rest.", gold, textColor);
        Step(c, font, "Final bet.", "One more round of betting.", gold, textColor);
        Step(c, font, "Showdown.", "The higher hand takes the pot; equal hands split it. Folding gives up the pot.", gold, textColor);
        Spacer(c, 4f);
        Divider(c, rule, 1f);
        Spacer(c, 4f);

        SectionHeader(c, font, "HAND RANKINGS", gold);
        var sub = MakeText(c, "Rankings note", font, "Highest to lowest", 15, textColor, FontStyle.Italic);
        sub.alignment = TextAnchor.MiddleLeft;
        Pref(sub.gameObject, 20f);

        var grid = new GameObject("Rankings", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        grid.transform.SetParent(c, false);
        var hlg = grid.GetComponent<HorizontalLayoutGroup>();
        hlg.spacing = 24f;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = true;
        hlg.childForceExpandHeight = false;
        var left = RankColumn((RectTransform)grid.transform);
        var right = RankColumn((RectTransform)grid.transform);
        RankRow(left, font, "Five of a Kind", textColor);
        RankRow(left, font, "Four of a Kind", textColor);
        RankRow(left, font, "Full House", textColor);
        RankRow(left, font, "Straight", textColor);
        RankRow(right, font, "Three of a Kind", textColor);
        RankRow(right, font, "Two Pair", textColor);
        RankRow(right, font, "One Pair", textColor);
        RankRow(right, font, "High Die", textColor);
        Spacer(c, 4f);
        Divider(c, rule, 1f);
        Spacer(c, 4f);

        SectionHeader(c, font, "END OF THE GAME", gold);
        Body(c, font, "Play ends when either player has fewer than 5 coins before a hand. The player with the most coins wins.", textColor);

        Spacer(c, 8f);
        var closeRow = new GameObject("Close row", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        closeRow.transform.SetParent(c, false);
        var ch = closeRow.GetComponent<HorizontalLayoutGroup>();
        ch.childAlignment = TextAnchor.MiddleCenter;
        ch.childControlWidth = false;
        ch.childControlHeight = false;
        Pref(closeRow, 52f);
        var cGo = new GameObject("Close", typeof(RectTransform), typeof(Image), typeof(Button));
        cGo.transform.SetParent(closeRow.transform, false);
        ((RectTransform)cGo.transform).sizeDelta = new Vector2(180f, 50f);
        StyleButton(cGo, buttonColor, CloseRules);
        FillText(MakeText((RectTransform)cGo.transform, "Label", font, "Close", 22, textColor, FontStyle.Bold));

        rulesBox.SetActive(false);
    }

    static void Pref(GameObject go, float height)
    {
        var le = go.GetComponent<LayoutElement>();
        if (le == null) le = go.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;
    }

    static void Spacer(RectTransform parent, float height)
    {
        var go = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        Pref(go, height);
    }

    static void Divider(RectTransform parent, Color color, float height)
    {
        var go = new GameObject("Divider", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        go.GetComponent<Image>().color = color;
        go.GetComponent<Image>().raycastTarget = false;
        Pref(go, height);
    }

    static void SectionHeader(RectTransform parent, Font font, string text, Color gold)
    {
        var t = MakeText(parent, text, font, text, 18, gold, FontStyle.Bold);
        t.alignment = TextAnchor.MiddleLeft;
        Pref(t.gameObject, 26f);
    }

    static void Body(RectTransform parent, Font font, string text, Color color)
    {
        var t = MakeText(parent, "Body", font, text, 17, color, FontStyle.Normal);
        t.alignment = TextAnchor.UpperLeft;
        t.lineSpacing = 1.15f;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
    }

    // "Ante." in gold bold, followed by the rule, on one wrapped line.
    static void Step(RectTransform parent, Font font, string name, string text, Color gold, Color color)
    {
        var t = MakeText(parent, name, font, "<b><color=#" + ColorUtility.ToHtmlStringRGB(gold) + ">" + name + "</color></b>  " + text, 17, color, FontStyle.Normal);
        t.supportRichText = true;
        t.alignment = TextAnchor.UpperLeft;
        t.lineSpacing = 1.15f;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
    }

    static RectTransform RankColumn(RectTransform parent)
    {
        var go = new GameObject("Column", typeof(RectTransform), typeof(VerticalLayoutGroup));
        go.transform.SetParent(parent, false);
        var v = go.GetComponent<VerticalLayoutGroup>();
        v.spacing = 4f;
        v.childControlWidth = true;
        v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;
        return (RectTransform)go.transform;
    }

    static void RankRow(RectTransform column, Font font, string hand, Color color)
    {
        var name = MakeText(column, hand, font, hand, 17, color, FontStyle.Normal);
        name.alignment = TextAnchor.MiddleCenter;
        Pref(name.gameObject, 26f);
    }

    static void StyleButton(GameObject go, Color baseColor, UnityEngine.Events.UnityAction onClick)
    {
        go.GetComponent<Image>().color = Color.white;
        var b = go.GetComponent<Button>();
        var c = b.colors;
        c.normalColor = baseColor;
        c.highlightedColor = Color.Lerp(baseColor, Color.white, 0.25f);
        c.pressedColor = Color.Lerp(baseColor, Color.black, 0.25f);
        c.selectedColor = baseColor;
        b.colors = c;
        b.onClick.AddListener(onClick);
    }

    static void FillText(Text t)
    {
        var r = t.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(4f, 4f);
        r.offsetMax = new Vector2(-4f, -4f);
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
