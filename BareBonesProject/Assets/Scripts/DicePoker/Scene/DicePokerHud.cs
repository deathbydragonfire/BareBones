using DicePoker;
using DicePoker.Unity;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

/// <summary>
/// The on-screen interface for Dice Poker: just the action buttons. Everything else (bets, the pot, who won)
/// is shown on the table by the dice and coins. The only text is a short note when an action is refused.
/// It builds its own uGUI canvas at start-up, so it needs no scene setup beyond a <see cref="DicePokerGame"/>
/// and a <see cref="DicePokerTable"/>. It only ever reads the player's view of the game.
/// </summary>
public class DicePokerHud : MonoBehaviour
{
    [SerializeField] DicePokerGame game;
    [SerializeField] DicePokerTable table;

    [Header("Look")]
    [SerializeField] Color panelColor = new Color(0.07f, 0.05f, 0.04f, 0.82f);
    [SerializeField] Color buttonColor = new Color(0.55f, 0.38f, 0.18f, 1f);
    [SerializeField] Color accentButtonColor = new Color(0.78f, 0.58f, 0.22f, 1f);
    [SerializeField] Color textColor = new Color(0.96f, 0.91f, 0.80f, 1f);
    [SerializeField] Color errorColor = new Color(1f, 0.55f, 0.4f, 1f);
    [Tooltip("Fold: a muted red, so it reads as the way out.")]
    [SerializeField] Color foldColor = new Color(0.52f, 0.2f, 0.16f, 1f);
    [Tooltip("Check / Call: the safe, everyday choice.")]
    [SerializeField] Color callColor = new Color(0.22f, 0.5f, 0.3f, 1f);
    [Tooltip("Bet / Raise: the aggressive choice.")]
    [SerializeField] Color raiseColor = new Color(0.85f, 0.55f, 0.16f, 1f);
    [Tooltip("The small helper buttons for the bet size (−, +, Pot, All in).")]
    [SerializeField] Color chipColor = new Color(0.32f, 0.25f, 0.19f, 1f);
    [Tooltip("Background of the bet-size group.")]
    [SerializeField] Color groupColor = new Color(0.15f, 0.11f, 0.08f, 0.95f);

    Font font;
    Text toastText;
    RectTransform startBar, betBar, lockBar, nextBar, raiseGroup;
    Button foldButton, checkCallButton, minusButton, plusButton, potButton, allInButton, raiseButton;
    Button lockButton, nextButton;
    Text saveHint;
    Text checkCallLabel, amountLabel, raiseLabel, lockLabel, nextLabel;
    CanvasGroup toastGroup;

    int amount = 1;
    bool wasMyTurn;
    float toastUntil;
    bool lastThinking, lastRolling;

    public void Configure(DicePokerGame game, DicePokerTable table)
    {
        this.game = game;
        this.table = table;
    }

    void Awake()
    {
        if (game == null) game = FindAnyObjectByType<DicePokerGame>();
        if (table == null) table = FindAnyObjectByType<DicePokerTable>();
    }

    void Start()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        EnsureEventSystem();
        BuildUi();
        game.StateChanged += _ => Refresh();
        game.ActionRejected += ShowToast;
        game.ComputerThinking += _ => Refresh();
        if (table != null) table.LocksChanged += Refresh;
        Refresh();
    }

    void Update()
    {
        bool rolling = table != null && table.PlayerDiceRolling;
        if (rolling != lastRolling || game.IsComputerThinking != lastThinking) Refresh();
        if (toastGroup != null)
            toastGroup.alpha = Mathf.Clamp01((toastUntil - Time.unscaledTime) / 0.4f);
    }

    // ---------------------------------------------------------------- refresh

    void Refresh()
    {
        if (betBar == null) return;
        var v = game.PlayerView;
        // Before the first hand, only the Start button shows.
        startBar.gameObject.SetActive(v == null);
        if (v == null)
        {
            betBar.gameObject.SetActive(false);
            lockBar.gameObject.SetActive(false);
            nextBar.gameObject.SetActive(false);
            saveHint.gameObject.SetActive(false);
            return;
        }
        var legal = v.Legal;
        lastRolling = table != null && table.PlayerDiceRolling;
        lastThinking = game.IsComputerThinking;

        // Betting
        bool myTurn = legal.YourTurn;
        if (myTurn && !wasMyTurn) amount = DefaultAmount(v);
        wasMyTurn = myTurn;
        amount = Mathf.Clamp(amount, 1, Mathf.Max(1, legal.MaxRaise));
        // The bar only shows when you can act: no greyed-out buttons while the computer moves or dice roll.
        bool canAct = myTurn && !lastRolling;
        betBar.gameObject.SetActive(v.Phase == Phase.Bet && canAct);
        checkCallLabel.text = legal.ToCall > 0 ? $"Call {legal.ToCall}" : "Check";
        bool canRaise = legal.MaxRaise > 0;
        raiseGroup.gameObject.SetActive(canRaise);
        minusButton.interactable = amount > 1;
        plusButton.interactable = amount < legal.MaxRaise;
        amountLabel.text = amount.ToString();
        raiseLabel.text = legal.ToCall > 0 ? $"Raise {amount}" : $"Bet {amount}";

        // Locking
        lockBar.gameObject.SetActive(v.Phase == Phase.Lock);
        lockButton.interactable = legal.CanLock && !lastRolling;
        lockLabel.text = legal.CanLock ? "Reroll" : "Locked in";
        // Hint sits just above the lock bar while you can still choose which dice to keep.
        saveHint.gameObject.SetActive(v.Phase == Phase.Lock && legal.CanLock && !lastRolling);

        // Between hands
        nextBar.gameObject.SetActive(v.Phase == Phase.HandOver || v.Phase == Phase.GameOver);
        nextLabel.text = v.Phase == Phase.GameOver ? "Rematch" : "Next hand";
        nextButton.interactable = v.Phase == Phase.GameOver || !v.Ready[DicePokerConstants.PlayerSeat];
    }

    static int DefaultAmount(SeatView v) => Mathf.Clamp(Mathf.RoundToInt(v.Pot / 2f), 1, Mathf.Max(1, v.Legal.MaxRaise));

    void ShowToast(string message)
    {
        toastText.text = message;
        toastUntil = Time.unscaledTime + 2.5f;
    }

    // ---------------------------------------------------------------- actions

    void OnCheckCall()
    {
        if (game.PlayerLegal.ToCall > 0) game.Call();
        else game.Check();
    }

    void SetAmount(int n)
    {
        amount = Mathf.Clamp(n, 1, Mathf.Max(1, game.PlayerLegal.MaxRaise));
        Refresh();
    }

    void OnRaise() => game.Raise(amount);

    void OnLock()
    {
        if (table != null) table.SubmitLock();
    }

    void OnNext()
    {
        if (game.PlayerView.Phase == Phase.GameOver) game.Rematch();
        else game.NextHand();
    }

    // ---------------------------------------------------------------- building the UI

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

    void BuildUi()
    {
        var canvasGo = new GameObject("Dice Poker HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        var root = (RectTransform)canvasGo.transform;

        // Bottom: action bars (only one shows at a time).
        startBar = Bar(root, "Start bar");
        AddButton(startBar, "Start", 240, () => { if (!game.HasStarted) game.StartNewGame(); }, out _, accent: true);

        // Betting, left to right from passive to aggressive: Fold | Check/Call | the bet-size group with Bet/Raise.
        betBar = Bar(root, "Bet bar");
        betBar.GetComponent<HorizontalLayoutGroup>().spacing = 14;
        betBar.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
        betBar.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        foldButton = AddButton(betBar, "Fold", 150, () => game.Fold(), out _, foldColor, height: 76);
        checkCallButton = AddButton(betBar, "Check", 210, OnCheckCall, out checkCallLabel, callColor, height: 76, fontSize: 28);

        // The bet size and the Bet/Raise button sit together in their own panel, so they read as one choice.
        raiseGroup = Group(betBar, "Raise group", vertical: false, spacing: 12, padding: 10, groupColor);
        var sizing = Group(raiseGroup, "Bet size", vertical: true, spacing: 8, padding: 0, null);
        var presets = Group(sizing, "Presets", vertical: false, spacing: 8, padding: 0, null);
        // Half the pot is already the starting amount, so only the bigger presets get buttons.
        // Two presets of 134 + 8 spacing span the stepper below (70 + 120 + 70 + 2 × 8).
        potButton = AddButton(presets, "Pot", 134, () => SetAmount(game.PlayerView.Pot), out _, chipColor, height: 38, fontSize: 19);
        allInButton = AddButton(presets, "All in", 134, () => SetAmount(game.PlayerLegal.MaxRaise), out _, chipColor, height: 38, fontSize: 19);
        var stepper = Group(sizing, "Stepper", vertical: false, spacing: 8, padding: 0, null);
        minusButton = AddButton(stepper, "–", 70, () => SetAmount(amount - 1), out _, chipColor, height: 46, fontSize: 28);
        var amountBox = new GameObject("Amount", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        amountBox.transform.SetParent(stepper, false);
        amountBox.GetComponent<Image>().color = new Color(0.05f, 0.04f, 0.03f, 1f);
        amountBox.GetComponent<LayoutElement>().preferredWidth = 120;
        amountBox.GetComponent<LayoutElement>().preferredHeight = 46;
        amountLabel = Label((RectTransform)amountBox.transform, "Amount label", 30, TextAnchor.MiddleCenter, FontStyle.Bold);
        Fill(amountLabel.rectTransform, 2);
        plusButton = AddButton(stepper, "+", 70, () => SetAmount(amount + 1), out _, chipColor, height: 46, fontSize: 28);
        raiseButton = AddButton(raiseGroup, "Bet", 190, OnRaise, out raiseLabel, raiseColor, height: 92, fontSize: 28);

        lockBar = Bar(root, "Lock bar");
        lockButton = AddButton(lockBar, "Lock in", 360, OnLock, out lockLabel, accent: true);

        nextBar = Bar(root, "Next bar");
        nextButton = AddButton(nextBar, "Next hand", 260, OnNext, out nextLabel, accent: true);

        // Small hint just above the lock bar: how to keep dice.
        saveHint = Label(root, "Save hint", 20, TextAnchor.MiddleCenter);
        saveHint.text = "Click to save any dice";
        var hintRect = saveHint.rectTransform;
        hintRect.anchorMin = hintRect.anchorMax = new Vector2(0.5f, 0);
        hintRect.pivot = new Vector2(0.5f, 0);
        hintRect.anchoredPosition = new Vector2(0, 114);
        hintRect.sizeDelta = new Vector2(600, 30);
        saveHint.gameObject.SetActive(false);

        // Above the bars: rejected-action messages.
        var toast = new GameObject("Toast", typeof(RectTransform), typeof(CanvasGroup));
        toast.transform.SetParent(root, false);
        var toastRect = (RectTransform)toast.transform;
        toastRect.anchorMin = toastRect.anchorMax = new Vector2(0.5f, 0);
        toastRect.pivot = new Vector2(0.5f, 0);
        toastRect.anchoredPosition = new Vector2(0, 120);
        toastRect.sizeDelta = new Vector2(900, 44);
        toastGroup = toast.GetComponent<CanvasGroup>();
        toastGroup.alpha = 0;
        toastGroup.blocksRaycasts = false;
        toastText = Label(toastRect, "Toast text", 24, TextAnchor.MiddleCenter, FontStyle.Bold);
        toastText.color = errorColor;
        Fill(toastText.rectTransform, 0);
    }

    RectTransform Panel(RectTransform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = pivot == Vector2.zero ? new Vector2(anchor.x, anchor.y) : pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        go.GetComponent<Image>().color = panelColor;
        return rect;
    }

    RectTransform Bar(RectTransform parent, string name)
    {
        var bar = Panel(parent, name, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 24), new Vector2(0, 84));
        var layout = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(10, 10, 10, 10);
        layout.spacing = 10;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;
        var fitter = bar.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        return bar;
    }

    /// <summary>A row or column that lays out its children, with an optional background.</summary>
    RectTransform Group(RectTransform parent, string name, bool vertical, float spacing, int padding, Color? background)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        if (background.HasValue) go.AddComponent<Image>().color = background.Value;
        HorizontalOrVerticalLayoutGroup layout = vertical
            ? go.AddComponent<VerticalLayoutGroup>()
            : go.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(padding, padding, padding, padding);
        layout.spacing = spacing;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        return (RectTransform)go.transform;
    }

    Button AddButton(RectTransform parent, string text, float width, UnityEngine.Events.UnityAction onClick, out Text label,
        bool accent = false) => AddButton(parent, text, width, onClick, out label, accent ? accentButtonColor : buttonColor);

    Button AddButton(RectTransform parent, string text, float width, UnityEngine.Events.UnityAction onClick, out Text label,
        Color baseColor, float height = -1f, int fontSize = 24)
    {
        var go = new GameObject(text + " button", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        var element = go.GetComponent<LayoutElement>();
        element.preferredWidth = width;
        if (height > 0f) element.preferredHeight = height;
        var image = go.GetComponent<Image>();
        image.color = Color.white;
        var button = go.GetComponent<Button>();
        var colors = button.colors;
        colors.normalColor = baseColor;
        colors.highlightedColor = Color.Lerp(baseColor, Color.white, 0.25f);
        colors.pressedColor = Color.Lerp(baseColor, Color.black, 0.25f);
        colors.selectedColor = baseColor;
        colors.disabledColor = new Color(0.3f, 0.27f, 0.24f, 0.6f);
        button.colors = colors;
        button.onClick.AddListener(onClick);
        label = Label((RectTransform)go.transform, "Label", fontSize, TextAnchor.MiddleCenter, FontStyle.Bold);
        label.text = text;
        Fill(label.rectTransform, 6);
        return button;
    }

    Text Label(RectTransform parent, string name, int size, TextAnchor align, FontStyle style = FontStyle.Normal)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.fontStyle = style;
        text.alignment = align;
        text.color = textColor;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;
        return text;
    }

    static void Fill(RectTransform rect, float inset)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);
    }
}
