using System.Collections.Generic;
using DicePoker;
using DicePoker.Unity;
using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// The 3D side of Dice Poker: puts the dice and coins on the table and keeps them in step with the game.
///
/// It only reads the player's view (<see cref="DicePokerGame.PlayerView"/>), so it can never show the computer's
/// hidden dice: those are drawn blank until they're revealed. Every number shown comes from the game's state; the
/// roll animation is cosmetic.
///
/// Layout is in <see cref="tableTop"/>'s space: its origin is the middle of the table surface, +Z points from the
/// player toward the computer, +X to the player's right.
/// </summary>
public class DicePokerTable : MonoBehaviour
{
    const int Dice = DicePokerConstants.Dice;

    [SerializeField] DicePokerGame game;
    [SerializeField] DicePokerAssets assets;
    [Tooltip("Middle of the table surface. +Z points from the player toward the computer.")]
    [SerializeField] Transform tableTop;
    [Tooltip("Optional: switches to the table-top view while playing and the wide view when the game ends.")]
    [SerializeField] CameraViewController cameraViews;

    [Header("Dice layout")]
    [SerializeField] float diceScale = 1.75f;
    [Tooltip("Distance between neighbouring dice in a row, centre to centre.")]
    [SerializeField] float diceSpacing = 0.2f;
    [Tooltip("Distance from the table's middle to your row of dice.")]
    [SerializeField] float playerRowDistance = 0.38f;
    [Tooltip("Distance from the table's middle to the computer's row of dice.")]
    [SerializeField] float computerRowDistance = 0.6f;
    [Tooltip("How far a locked die slides toward the middle.")]
    [SerializeField] float lockSlide = 0.22f;
    [Tooltip("How far your die lifts when the pointer is over it while you choose locks.")]
    [SerializeField] float hoverLift = 0.03f;
    [Tooltip("Delay between dice of one handful leaving the hand, in seconds.")]
    [SerializeField] float rollStagger = 0.05f;

    [Header("Throwing")]
    [Tooltip("Where your dice are thrown from: your hand, off your edge of the table (x across, y up, z toward the middle). " +
             "The computer throws from the mirrored spot.")]
    [SerializeField] Vector3 throwFrom = new Vector3(0.3f, 0.35f, -1.6f);
    [Tooltip("Size of the patch around each row where thrown dice land (across, toward the middle) before sliding into line.")]
    [SerializeField] Vector2 landingArea = new Vector2(1.15f, 0.4f);
    [Tooltip("How far past the row (toward the middle) the landing patch is centred.")]
    [SerializeField] float landingPastRow = 0.06f;
    [Tooltip("Seconds after you throw before the computer throws.")]
    [SerializeField] float computerThrowDelay = 0.35f;
    [Tooltip("Seconds a handful of dice lies where it landed, once every die has stopped, before they slide into line.")]
    [SerializeField] float settlePause = 0.7f;

    [Header("Coins")]
    [Tooltip("Size of each coin model. Every coin is its own model: a stack of 100 is 100 coins.")]
    [SerializeField] float coinScale = 0.55f;
    [Tooltip("Coins in one column before a new column starts.")]
    [SerializeField] int coinsPerColumn = 20;
    [Tooltip("Columns side by side before a new row of columns starts.")]
    [SerializeField] int columnsPerRow = 4;
    [Tooltip("How far each column sits off its tidy spot, as a share of a coin's width.")]
    [SerializeField, Range(0f, 1f)] float columnScatter = 0.3f;
    [Tooltip("How far each coin sits off the middle of its column, as a share of a coin's width.")]
    [SerializeField, Range(0f, 0.5f)] float coinScatter = 0.12f;
    [Tooltip("How much a column leans, per coin of height, as a share of a coin's width.")]
    [SerializeField, Range(0f, 0.05f)] float coinLean = 0.012f;
    [Tooltip("Largest tilt of a single coin, in degrees.")]
    [SerializeField, Range(0f, 15f)] float coinTilt = 4f;
    [Tooltip("Columns side by side in the pot before a new row starts. The pot is centred both ways.")]
    [SerializeField] int potColumnsPerRow = 8;
    [Tooltip("Where your coins sit.")]
    [SerializeField] Vector3 playerStackPosition = new Vector3(0.75f, 0f, -0.4f);
    [Tooltip("Where the computer's coins sit.")]
    [SerializeField] Vector3 computerStackPosition = new Vector3(-0.75f, 0f, 0.6f);
    [Tooltip("Where the pot sits.")]
    [SerializeField] Vector3 potPosition = new Vector3(0f, 0f, 0.12f);

    [Header("Coin movement")]
    [Tooltip("Seconds for one coin to fly from a stack into the pot.")]
    [SerializeField] float coinTossDuration = 0.45f;
    [Tooltip("How high a tossed coin arcs.")]
    [SerializeField] float coinTossHeight = 0.12f;
    [Tooltip("Delay between coins of one bet leaving the stack.")]
    [SerializeField] float coinTossStagger = 0.04f;
    [Tooltip("However big the bet, its coins all leave within this many seconds.")]
    [SerializeField] float maxTossSpread = 0.6f;
    [Tooltip("Seconds for the pot to slide to the winner.")]
    [SerializeField] float potSlideDuration = 0.8f;
    [Tooltip("Seconds the showdown hands stay on screen before the pot moves.")]
    [SerializeField] float showdownPause = 0.8f;
    [Tooltip("Seconds for coins left in a pile to settle into their new places.")]
    [SerializeField] float coinShuffleDuration = 0.25f;

    readonly DieView[] playerDice = new DieView[Dice];
    readonly DieView[] computerDice = new DieView[Dice];
    readonly bool[] pendingKeep = new bool[Dice];
    readonly bool[] computerLocked = new bool[Dice];

    int shownHand = -1;
    bool shownReroll;
    bool shownShowdown;
    int hovered = -1;
    float dieHalfHeight;

    Transform coinTemplate;
    float coinThickness;
    float coinDiameter;

    /// <summary>The dice you've marked to lock but not yet locked in.</summary>
    public IReadOnlyList<bool> PendingKeep => pendingKeep;
    /// <summary>True while any of your dice is still rolling, or lying where it landed before sliding into line.</summary>
    public bool PlayerDiceRolling
    {
        get
        {
            foreach (var d in playerDice)
                if (d != null && (d.IsRolling || d.IsHeld)) return true;
            return false;
        }
    }

    /// <summary>One side's thrown dice: they slide into line together, a moment after the last one stops.</summary>
    sealed class Handful
    {
        public readonly List<DieView> Dice = new List<DieView>();
        public float StillSince = -1f;
    }

    readonly Handful[] handfuls = { new Handful(), new Handful() };
    public DicePokerGame Game => game;
    /// <summary>Fired when you mark or unmark a die to lock.</summary>
    public event System.Action LocksChanged;

    /// <summary>Wires the table up from code (used by <see cref="DicePokerBootstrap"/>).</summary>
    public void Configure(DicePokerGame game, DicePokerAssets assets, Transform tableTop, CameraViewController cameraViews)
    {
        this.game = game;
        this.assets = assets;
        this.tableTop = tableTop;
        this.cameraViews = cameraViews;
    }

    void Awake()
    {
        if (game == null) game = FindAnyObjectByType<DicePokerGame>();
        if (assets == null) assets = DicePokerAssets.Load();
        if (tableTop == null) tableTop = transform;
        if (cameraViews == null) cameraViews = FindAnyObjectByType<CameraViewController>();
    }

    void Start()
    {
        if (game == null || assets == null || assets.diePrefab == null)
        {
            Debug.LogError("DicePokerTable needs a DicePokerGame and a die prefab (DicePokerAssets).", this);
            enabled = false;
            return;
        }
        SpawnDice();
        SetUpCoins();
        game.StateChanged += OnStateChanged;
        if (game.PlayerView != null) OnStateChanged(game.PlayerView);
        // Before the first hand: both full stacks on the table, an empty pot, and the dice still in hand.
        else if (coinTemplate != null) SnapCoins(new[] { DicePokerConstants.StartingCoins, DicePokerConstants.StartingCoins, 0 });
        // The camera rig picks its own start view in its Start; take over a frame later.
        if (cameraViews != null) StartCoroutine(ShowTableTopNextFrame());
    }

    System.Collections.IEnumerator ShowTableTopNextFrame()
    {
        yield return null;
        if (game.PlayerView == null || game.PlayerView.Phase != Phase.GameOver) cameraViews.ShowTableTop();
    }

    void OnDestroy()
    {
        if (game != null) game.StateChanged -= OnStateChanged;
    }

    // ---------------------------------------------------------------- player input (used by the HUD too)

    /// <summary>Marks or unmarks one of your dice to lock in. Only while you're choosing.</summary>
    public void ToggleLock(int index)
    {
        if (!game.PlayerLegal.CanLock || index < 0 || index >= Dice) return;
        pendingKeep[index] = !pendingKeep[index];
        LayOutDice(game.PlayerView);
        LocksChanged?.Invoke();
    }

    /// <summary>Locks in the marked dice.</summary>
    public bool SubmitLock() => game.Lock((bool[])pendingKeep.Clone());

    void Update()
    {
        UpdatePointer();
        UpdateHandfuls();
        UpdateCoinMotion();
    }

    void UpdatePointer()
    {
        int over = -1;
        bool clicked = false;
#if ENABLE_INPUT_SYSTEM
        var mouse = Mouse.current;
        var cam = Camera.main;
        bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        if (mouse != null && cam != null && !overUi && game.PlayerLegal.CanLock)
        {
            var ray = cam.ScreenPointToRay(mouse.position.ReadValue());
            if (Physics.Raycast(ray, out var hit, 100f))
            {
                var die = hit.collider.GetComponentInParent<DieView>();
                over = System.Array.IndexOf(playerDice, die);
            }
            clicked = mouse.leftButton.wasPressedThisFrame;
        }
#endif
        if (over != hovered)
        {
            hovered = over;
            LayOutDice(game.PlayerView);
        }
        if (clicked && over >= 0) ToggleLock(over);
    }

    // ---------------------------------------------------------------- dice

    void SpawnDice()
    {
        for (int i = 0; i < Dice; i++)
        {
            playerDice[i] = SpawnDie("Your die " + (i + 1));
            computerDice[i] = SpawnDie("Computer die " + (i + 1));
        }
        dieHalfHeight = 0f;
        var r = playerDice[0].GetComponentInChildren<Renderer>();
        if (r != null) dieHalfHeight = r.bounds.extents.y / tableTop.lossyScale.y;
        for (int i = 0; i < Dice; i++)
        {
            playerDice[i].Place(RestPosition(true, i, false, false), 0f);
            computerDice[i].Place(RestPosition(false, i, false, false), 180f);
            playerDice[i].ShowValue(1 + i);
            computerDice[i].SetHidden(true);
            computerDice[i].ShowValue(1 + i);
            // Nothing on the table until the first throw.
            playerDice[i].PutAway(throwFrom);
            computerDice[i].PutAway(new Vector3(-throwFrom.x, throwFrom.y, -throwFrom.z));
        }
    }

    DieView SpawnDie(string dieName)
    {
        var go = Instantiate(assets.diePrefab, tableTop);
        go.name = dieName;
        go.transform.localScale = Vector3.one * diceScale;
        var view = go.GetComponent<DieView>();
        view.CenterModel();
        return view;
    }

    /// <summary>
    /// Throws some of one side's dice in from off the table. Each lands at its own random spot near its row (clear of
    /// the other dice) and then slides into line. Faces come from <paramref name="value"/>, i.e. the game's state.
    /// </summary>
    void ThrowDice(bool player, bool[] which, System.Func<int, int> value, float delay)
    {
        var dice = player ? playerDice : computerDice;
        var taken = new List<Vector3>();
        for (int i = 0; i < Dice; i++)
            if (!which[i]) taken.Add(RestPosition(player, i, player ? IsLocked(i) : computerLocked[i], false));

        Vector3 Mirror(Vector3 p) => player ? p : new Vector3(-p.x, p.y, -p.z);
        float row = player ? playerRowDistance : computerRowDistance;
        float clearance = diceSpacing * 0.85f;
        var throwing = new List<int>();
        for (int i = 0; i < Dice; i++)
            if (which[i]) throwing.Add(i);

        var spots = new List<Vector3>();
        foreach (int i in throwing)
        {
            Vector3 landing = RestPosition(player, i, false, false);
            for (int tries = 0; tries < 40; tries++)
            {
                var spot = Mirror(new Vector3(
                    Random.Range(-landingArea.x, landingArea.x) / 2f,
                    dieHalfHeight,
                    -(row - landingPastRow) + Random.Range(-landingArea.y, landingArea.y) / 2f));
                bool clear = true;
                foreach (var t in taken)
                    if ((new Vector2(t.x, t.z) - new Vector2(spot.x, spot.z)).magnitude < clearance) { clear = false; break; }
                if (!clear) continue;
                landing = spot;
                break;
            }
            taken.Add(landing);
            spots.Add(landing);
        }

        // Match spots to dice left to right, so each die slides into line without crossing another's path.
        spots.Sort((a, b) => a.x.CompareTo(b.x));
        var handful = handfuls[player ? 0 : 1];
        handful.StillSince = -1f;
        throwing.Sort((a, b) => RestPosition(player, a, false, false).x.CompareTo(RestPosition(player, b, false, false).x));
        for (int k = 0; k < throwing.Count; k++)
        {
            int i = throwing[k];
            // A handful leaves the hand together, fanned out a little.
            Vector3 from = Mirror(throwFrom + new Vector3(Random.Range(-0.08f, 0.08f), Random.Range(-0.03f, 0.03f), Random.Range(-0.05f, 0.05f)));
            dice[i].Throw(value(i), from, spots[k], delay + Random.Range(0, throwing.Count) * rollStagger);
            if (!handful.Dice.Contains(dice[i])) handful.Dice.Add(dice[i]);
        }
    }

    void UpdateHandfuls()
    {
        foreach (var h in handfuls)
        {
            if (h.Dice.Count == 0) continue;
            bool moving = false;
            foreach (var d in h.Dice)
                if (d.IsRolling) moving = true;
            if (moving)
            {
                h.StillSince = -1f;
                continue;
            }
            if (h.StillSince < 0f) h.StillSince = Time.time;
            if (Time.time - h.StillSince < settlePause) continue;
            foreach (var d in h.Dice) d.Release();
            h.Dice.Clear();
            h.StillSince = -1f;
        }
    }

    bool IsLocked(int i)
    {
        var kept = game.PlayerView?.You.Kept;
        return kept != null ? kept[i] : pendingKeep[i];
    }

    Vector3 RestPosition(bool player, int i, bool locked, bool lifted)
    {
        float x = (i - (Dice - 1) / 2f) * diceSpacing;
        float z = (player ? playerRowDistance : computerRowDistance) - (locked ? lockSlide : 0f);
        float y = dieHalfHeight + (lifted ? hoverLift : 0f);
        // The computer's row is mirrored, so its first die is on its own left.
        return player ? new Vector3(x, y, -z) : new Vector3(-x, y, z);
    }

    void OnStateChanged(SeatView v)
    {
        bool hasDice = v.You.Dice.Length == Dice;

        // A new hand: everyone rolls all five.
        if (hasDice && v.HandNo != shownHand)
        {
            shownHand = v.HandNo;
            shownReroll = false;
            shownShowdown = false;
            for (int i = 0; i < Dice; i++)
            {
                pendingKeep[i] = false;
                computerLocked[i] = false;
            }
            LayOutDice(v);
            var all = new[] { true, true, true, true, true };
            ThrowDice(true, all, i => v.You.Dice[i], 0f);
            for (int i = 0; i < Dice; i++) computerDice[i].SetHidden(true);
            // The computer's dice are hidden: tumble them onto any face, it's drawn blank.
            ThrowDice(false, all, _ => Random.Range(1, 7), computerThrowDelay);
        }

        // Both sides locked in: unlocked dice re-roll; the computer's locked dice are revealed.
        bool rerolled = hasDice && v.Round == 2 && v.You.Kept != null;
        if (rerolled && !shownReroll)
        {
            shownReroll = true;
            var mineAgain = new bool[Dice];
            var theirsAgain = new bool[Dice];
            for (int i = 0; i < Dice; i++)
            {
                mineAgain[i] = !v.You.Kept[i];
                var shown = v.Them.Dice[i];
                computerLocked[i] = shown.HasValue;
                theirsAgain[i] = !shown.HasValue;
                if (shown.HasValue)
                {
                    computerDice[i].SetHidden(false);
                    computerDice[i].ShowValue(shown.Value);
                }
            }
            LayOutDice(v);
            ThrowDice(true, mineAgain, i => v.You.Dice[i], 0f);
            ThrowDice(false, theirsAgain, _ => Random.Range(1, 7), computerThrowDelay);
        }

        // Showdown: every die is shown.
        if (hasDice && v.Result != null && v.Result.Hands != null && !shownShowdown)
        {
            shownShowdown = true;
            for (int i = 0; i < Dice; i++)
            {
                playerDice[i].FinishRollNow();
                var shown = v.Them.Dice[i];
                if (!shown.HasValue) continue;
                computerDice[i].FinishRollNow();
                computerDice[i].SetHidden(false);
                computerDice[i].ShowValue(shown.Value);
            }
        }

        LayOutDice(v);
        UpdateCoins(v);

        if (cameraViews != null)
        {
            if (v.Phase == Phase.GameOver) cameraViews.ShowWide();
            else if (cameraViews.CurrentView == CameraViewController.View.Wide) cameraViews.ShowTableTop();
        }
    }

    /// <summary>Slides each die to where it belongs: locked dice toward the middle, a hovered die lifted.</summary>
    void LayOutDice(SeatView v)
    {
        if (v == null || playerDice[0] == null) return;
        var kept = v.You.Kept;
        bool choosing = v.Legal.CanLock;
        for (int i = 0; i < Dice; i++)
        {
            bool locked = kept != null ? kept[i] : pendingKeep[i];
            playerDice[i].SetRestPosition(RestPosition(true, i, locked, choosing && hovered == i), false);
            computerDice[i].SetRestPosition(RestPosition(false, i, computerLocked[i], false), false);
        }
    }

    // ---------------------------------------------------------------- coins
    //
    // Every coin is its own model and belongs to one of three piles: yours, the computer's, or the pot.
    // When the counts change, the right number of coins come off the top of one pile and travel to
    // another, so you can watch bets go in and the pot go to the winner.

    const int PlayerPile = 0, ComputerPile = 1, PotPile = 2;

    /// <summary>One move of a coin. A coin can have several queued, played one after another.</summary>
    struct CoinLeg
    {
        public Vector3 To;
        public Quaternion RotTo;
        public float Start, Duration, Arc;
    }

    sealed class Coin
    {
        public Transform T;
        public readonly Queue<CoinLeg> Legs = new Queue<CoinLeg>();
        public Vector3 From, LastTarget;
        public Quaternion RotFrom;
        public bool FromTaken;
    }

    readonly List<Coin>[] piles = { new List<Coin>(), new List<Coin>(), new List<Coin>() };
    readonly Stack<Coin> spareCoins = new Stack<Coin>();
    int coinHand = -1;
    int awardedHand = -1;
    /// <summary>When the queued coin movements finish; new ones start after it.</summary>
    float coinsBusyUntil;

    void SetUpCoins()
    {
        if (assets.coinPrefab == null) return;
        // The coin model keeps its modelling pivot, far from the mesh; wrap it so the coin sits centred on its origin.
        var wrapper = new GameObject("Coin template").transform;
        wrapper.SetParent(tableTop, false);
        var model = Instantiate(assets.coinPrefab, wrapper);
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        var r = model.GetComponentInChildren<Renderer>();
        if (r == null)
        {
            Destroy(wrapper.gameObject);
            return;
        }
        Vector3 center = wrapper.InverseTransformPoint(r.bounds.center);
        Vector3 size = wrapper.InverseTransformVector(r.bounds.size);
        model.transform.localPosition = -center + Vector3.up * Mathf.Abs(size.y) / 2f;
        wrapper.localScale = Vector3.one * coinScale;
        coinThickness = Mathf.Abs(size.y) * coinScale;
        coinDiameter = Mathf.Max(Mathf.Abs(size.x), Mathf.Abs(size.z)) * coinScale;
        wrapper.gameObject.SetActive(false);
        coinTemplate = wrapper;
    }

    void UpdateCoins(SeatView v)
    {
        if (coinTemplate == null) return;
        int mine = PlayerPile, theirs = ComputerPile;
        var target = new[] { v.You.Stack, v.Them.Stack, v.Pot };

        // First sight, or a rematch: put the coins down with this round's bets (the blinds) still in the stacks,
        // then let them move into the pot so the game always starts with an empty pot.
        int total = piles[0].Count + piles[1].Count + piles[2].Count;
        if (coinHand < 0 || v.HandNo < coinHand || total != target[0] + target[1] + target[2])
        {
            coinHand = v.HandNo;
            awardedHand = v.Result != null ? v.HandNo : -1;
            int inPot = v.Pot - v.You.RoundBet - v.Them.RoundBet;
            if (v.Result != null || inPot < 0) SnapCoins(target);
            else
            {
                SnapCoins(new[] { v.You.Stack + v.You.RoundBet, v.Them.Stack + v.Them.RoundBet, inPot });
                // A moment for the camera to settle before the blinds go in.
                coinsBusyUntil = Time.time + 0.6f;
                MoveCoinsTo(target);
            }
            return;
        }
        coinHand = v.HandNo;

        if (v.Result != null && awardedHand != v.HandNo)
        {
            awardedHand = v.HandNo;
            // Split the change in two: first the last bets go into the pot, then the pot goes to the winner.
            var before = (int[])target.Clone();
            int won = v.Result.Pot;
            if (v.Result.Winner == null)
            {
                int half = won / 2;
                before[mine] -= half;
                before[theirs] -= half;
                before[PotPile] += 2 * half;
            }
            else if (v.Result.Reason == ResultReason.Fold)
            {
                // A fold: the winner's uncalled bet comes back with the rest of the pot, in one go. Nobody paid
                // anything on this action, so the stacks stay as they are and the whole pot moves after.
                int winner = v.Result.Winner.Value == v.Seat ? mine : theirs;
                int loser = winner == mine ? theirs : mine;
                before[winner] = piles[winner].Count;
                before[loser] = target[loser];
                before[PotPile] = target[0] + target[1] + target[2] - before[winner] - before[loser];
            }
            else
            {
                int winner = v.Result.Winner.Value == v.Seat ? mine : theirs;
                before[winner] -= won;
                before[PotPile] += won;
            }
            MoveCoinsTo(before);
            // Give the hands a moment on screen before the pot moves.
            coinsBusyUntil = Mathf.Max(Time.time, coinsBusyUntil) + (v.Result.Hands != null ? showdownPause : 0.25f);
        }
        MoveCoinsTo(target);
    }

    /// <summary>Moves coins between piles until each holds its target count.</summary>
    void MoveCoinsTo(int[] target)
    {
        // Coins only ever go into or out of the pot in this game; anything else (rare) goes direct.
        // All the moves start together (a split pot goes to both sides at once).
        float start = Mathf.Max(Time.time, coinsBusyUntil);
        float end = start;
        for (int from = 0; from < 3; from++)
        {
            for (int to = 0; to < 3; to++)
            {
                if (from == to) continue;
                int surplus = piles[from].Count - target[from];
                int shortfall = target[to] - piles[to].Count;
                int n = Mathf.Min(surplus, shortfall);
                if (n > 0) end = Mathf.Max(end, Transfer(from, to, n, start));
            }
        }
        coinsBusyUntil = end;
    }

    /// <summary>Moves <paramref name="n"/> coins off the top of one pile onto another, starting at <paramref name="start"/>. Returns when they've all arrived.</summary>
    float Transfer(int from, int to, int n, float start)
    {
        bool potToWinner = from == PotPile;
        // Bets are tossed in a few at a time; the pot slides over as one heap.
        float duration = potToWinner ? potSlideDuration : coinTossDuration;
        float stagger = potToWinner ? 0f : Mathf.Min(coinTossStagger, maxTossSpread / Mathf.Max(1, n));
        float arc = potToWinner ? coinThickness * 2f : coinTossHeight;

        var source = piles[from];
        var dest = piles[to];
        int firstNew = dest.Count;
        for (int i = 0; i < n; i++)
        {
            var coin = source[source.Count - 1];
            source.RemoveAt(source.Count - 1);
            dest.Add(coin);
        }
        // The moved coins travel; the rest of both piles shuffle into their new places alongside.
        for (int i = 0; i < dest.Count; i++)
        {
            bool moved = i >= firstNew;
            float t0 = moved ? start + (i - firstNew) * stagger : start;
            Aim(dest[i], to, i, dest.Count, t0, moved ? duration : coinShuffleDuration, moved ? arc : 0f);
        }
        // Whatever's left of a stack closes up; what's left of the pot (an odd coin) stays put, so it isn't held
        // back from moving with the rest when the pot is split.
        if (!potToWinner)
            for (int i = 0; i < source.Count; i++)
                Aim(source[i], from, i, source.Count, start, coinShuffleDuration, 0f);
        return start + (n - 1) * stagger + duration;
    }

    void Aim(Coin c, int pile, int index, int count, float start, float duration, float arc)
    {
        Slot(pile, index, count, out var pos, out var rot);
        Vector3 current = c.Legs.Count > 0 ? c.LastTarget : c.T.localPosition;
        if ((current - pos).sqrMagnitude < 1e-8f) return;
        if (c.Legs.Count == 0) c.FromTaken = false;
        c.Legs.Enqueue(new CoinLeg { To = pos, RotTo = rot, Start = start, Duration = Mathf.Max(0.01f, duration), Arc = arc });
        c.LastTarget = pos;
    }

    void SnapCoins(int[] counts)
    {
        for (int p = 0; p < 3; p++)
        {
            var pile = piles[p];
            while (pile.Count > counts[p])
            {
                var c = pile[pile.Count - 1];
                pile.RemoveAt(pile.Count - 1);
                c.T.gameObject.SetActive(false);
                c.Legs.Clear();
                spareCoins.Push(c);
            }
            while (pile.Count < counts[p]) pile.Add(NewCoin());
            for (int i = 0; i < pile.Count; i++)
            {
                Slot(p, i, pile.Count, out var pos, out var rot);
                pile[i].T.localPosition = pos;
                pile[i].T.localRotation = rot;
                pile[i].Legs.Clear();
            }
        }
        coinsBusyUntil = Time.time;
    }

    void UpdateCoinMotion()
    {
        float now = Time.time;
        foreach (var pile in piles)
        {
            foreach (var c in pile)
            {
                if (c.Legs.Count == 0) continue;
                var leg = c.Legs.Peek();
                if (now < leg.Start) continue;
                if (!c.FromTaken)
                {
                    c.From = c.T.localPosition;
                    c.RotFrom = c.T.localRotation;
                    c.FromTaken = true;
                }
                float t = Mathf.Clamp01((now - leg.Start) / leg.Duration);
                float e = t * t * (3f - 2f * t);
                c.T.localPosition = Vector3.Lerp(c.From, leg.To, e) + Vector3.up * (leg.Arc * 4f * t * (1f - t));
                c.T.localRotation = Quaternion.Slerp(c.RotFrom, leg.RotTo, e);
                if (t >= 1f)
                {
                    c.Legs.Dequeue();
                    c.FromTaken = false;
                }
            }
        }
    }

    /// <summary>Where coin number <paramref name="index"/> of a pile of <paramref name="count"/> sits.</summary>
    void Slot(int pile, int index, int count, out Vector3 pos, out Quaternion rot)
    {
        bool centered = pile == PotPile;
        Vector3 origin = pile == PlayerPile ? playerStackPosition : pile == ComputerPile ? computerStackPosition : potPosition;
        float direction = pile == ComputerPile ? -1f : 1f;
        int perColumn = Mathf.Max(1, coinsPerColumn);
        int columns = Mathf.CeilToInt(count / (float)perColumn);
        // Columns run in rows away from the player (or toward, for the computer); the pot is centred both ways.
        int perRow = Mathf.Max(1, centered ? potColumnsPerRow : columnsPerRow);
        int rows = Mathf.CeilToInt(columns / (float)perRow);
        float step = coinDiameter * 1.2f; // room for the scatter below
        int c = index / perColumn, k = index % perColumn;
        int col = c % perRow, row = c / perRow;
        float rowsWide = Mathf.Min(columns, perRow);
        // Every other row sits half a column over, like coins pushed together by hand.
        float x = centered ? (col - (rowsWide - 1) / 2f) * step : col * step * direction;
        if (row % 2 == 1) x += step * 0.5f * direction;
        float z = (centered ? (row - (rows - 1) / 2f) * step : row * step * direction) * 0.9f;

        // Hand-stacked, not machined: each column sits a little off its spot and leans a little, and each coin is
        // a little off-centre and tilted. The wobble is fixed per coin, so resting coins never jitter.
        float d = coinDiameter;
        x += (Noise(pile, c, -1, 0) - 0.5f) * columnScatter * d;
        z += (Noise(pile, c, -1, 1) - 0.5f) * columnScatter * d;
        float leanAngle = Noise(pile, c, -1, 2) * Mathf.PI * 2f;
        float lean = Noise(pile, c, -1, 3) * coinLean * d * k;
        x += Mathf.Cos(leanAngle) * lean + (Noise(pile, c, k, 4) - 0.5f) * coinScatter * d;
        z += Mathf.Sin(leanAngle) * lean + (Noise(pile, c, k, 5) - 0.5f) * coinScatter * d;
        pos = origin + new Vector3(x, k * coinThickness, z);

        var tiltAxis = new Vector3(Noise(pile, c, k, 6) - 0.5f, 0f, Noise(pile, c, k, 7) - 0.5f);
        float tilt = Noise(pile, c, k, 8) * coinTilt;
        rot = Quaternion.AngleAxis(tilt, tiltAxis.sqrMagnitude > 1e-6f ? tiltAxis.normalized : Vector3.right)
            * Quaternion.AngleAxis(Noise(pile, c, k, 9) * 360f, Vector3.up);
    }

    /// <summary>A fixed pseudo-random 0..1 for one coin (or one column, with k = -1). Not the game's RNG.</summary>
    static float Noise(int pile, int column, int k, int salt)
    {
        unchecked
        {
            uint h = (uint)(pile * 73856093) ^ (uint)(column * 19349663) ^ (uint)((k + 7) * 83492791) ^ (uint)(salt * 2654435761u);
            h ^= h >> 16;
            h *= 0x7feb352d;
            h ^= h >> 15;
            h *= 0x846ca68b;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }
    }

    Coin NewCoin()
    {
        var c = spareCoins.Count > 0 ? spareCoins.Pop() : new Coin { T = Instantiate(coinTemplate, tableTop) };
        c.T.name = "Coin";
        c.T.gameObject.SetActive(true);
        return c;
    }
}
