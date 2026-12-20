using System.Collections;
using UnityEngine;

/// <summary>
/// Moves the skeleton opponent. His idle pose is wherever the IK hand targets sit when play starts; gestures move the
/// targets away from it and bring them back.
///
/// Rolling dice, when the computer throws:
///   1. Gather  - the hands come together around the roll point (a little shake while they hold the dice).
///   2. Throw   - the hands part slightly and push forward; the dice leave the hands at the end of it.
///   3. Return  - while the dice roll, the hands go back to the idle pose.
/// The controller tells the table how long 1 + 2 take, so the dice leave exactly at the end of the throw.
/// </summary>
public class SkeletonController : MonoBehaviour
{
    [SerializeField] DicePokerTable table;
    [SerializeField] Transform leftHandTarget;
    [SerializeField] Transform rightHandTarget;

    [Header("Rolling dice")]
    [Tooltip("Where the hands meet to roll, in front of him.")]
    [SerializeField] Transform rollPoint;

    [Tooltip("Seconds for the hands to come together.")]
    [SerializeField] float gatherDuration = 0.35f;
    [Tooltip("Seconds the cupped hands hold (and shake) the dice before throwing.")]
    [SerializeField] float holdDuration = 0.25f;
    [Tooltip("Seconds for the throw: hands part and push forward. The dice leave at the end of it.")]
    [SerializeField] float throwDuration = 0.15f;
    [Tooltip("Seconds for the hands to go back to the idle pose while the dice roll.")]
    [SerializeField] float returnDuration = 0.6f;

    [Tooltip("Distance between the hands when cupped around the dice.")]
    [SerializeField] float cupGap = 0.12f;
    [Tooltip("How far each hand turns its palm toward the other when cupped, in degrees.")]
    [SerializeField] float cupRoll = 70f;
    [Tooltip("Size of the shake while holding the dice.")]
    [SerializeField] float shakeAmplitude = 0.02f;
    [Tooltip("Shakes per second while holding the dice.")]
    [SerializeField] float shakeFrequency = 8f;

    [Tooltip("How far the hands push forward on the throw. The dice leave from there.")]
    [SerializeField] float throwReach = 0.15f;
    [Tooltip("How far each hand moves outward on the throw.")]
    [SerializeField] float throwSpread = 0.05f;
    [Tooltip("Share of the cup roll kept at the end of the throw (palms open toward the table).")]
    [SerializeField, Range(0f, 1f)] float throwRollKept = 0.35f;

    /// <summary>Seconds from the start of the gesture until the dice leave the hands.</summary>
    public float SecondsUntilRelease => gatherDuration + holdDuration + throwDuration;

    Pose idleLeft, idleRight;
    Transform releasePoint;
    Coroutine gesture;
    bool hooked;

    void Awake()
    {
        idleLeft = LocalPose(leftHandTarget);
        idleRight = LocalPose(rightHandTarget);
    }

    void OnEnable() => Hook();

    // The table may be built at startup after this object's Awake/OnEnable (DicePokerBootstrap), so look again here.
    void Start() => Hook();

    void Hook()
    {
        if (hooked) return;
        if (table == null) table = FindAnyObjectByType<DicePokerTable>();
        if (table == null) return;
        table.DiceThrowStarting += OnDiceThrowStarting;
        table.ComputerThrowDelay = SecondsUntilRelease;
        table.ComputerThrowPoint = ReleasePoint();
        hooked = true;
    }

    void OnDisable()
    {
        if (hooked && table != null)
        {
            table.DiceThrowStarting -= OnDiceThrowStarting;
            if (releasePoint != null && table.ComputerThrowPoint == releasePoint) table.ComputerThrowPoint = null;
        }
        hooked = false;
        if (gesture != null) StopCoroutine(gesture);
        gesture = null;
        ReturnToIdleNow();
    }

    /// <summary>Where the dice leave the hands: the roll point, pushed forward by the throw. Follows the roll point.</summary>
    Transform ReleasePoint()
    {
        if (rollPoint == null) return null;
        if (releasePoint == null)
        {
            releasePoint = new GameObject("Release Point (runtime)").transform;
            releasePoint.SetParent(rollPoint, false);
            releasePoint.gameObject.hideFlags = HideFlags.DontSave;
        }
        releasePoint.position = rollPoint.position + transform.forward * throwReach;
        return releasePoint;
    }

    void OnDiceThrowStarting(bool player, Vector3 from, float secondsUntilThrow)
    {
        if (player || rollPoint == null) return;
        RollDice(secondsUntilThrow);
    }

    /// <summary>Plays the roll gesture. The dice should leave the hands after <paramref name="secondsUntilRelease"/>.</summary>
    public void RollDice(float secondsUntilRelease)
    {
        if (leftHandTarget == null || rightHandTarget == null || rollPoint == null) return;
        if (gesture != null) StopCoroutine(gesture);
        gesture = StartCoroutine(RollRoutine(secondsUntilRelease));
    }

    /// <summary>Snaps both hands back to the idle pose.</summary>
    public void ReturnToIdleNow()
    {
        if (leftHandTarget == null || rightHandTarget == null) return;
        SetLocalPose(leftHandTarget, idleLeft);
        SetLocalPose(rightHandTarget, idleRight);
    }

    IEnumerator RollRoutine(float release)
    {
        // Fit the phases into the time we have: squeeze them if the dice go sooner, hold longer if later.
        float planned = SecondsUntilRelease;
        float scale = release < planned && planned > 0f ? release / planned : 1f;
        float gather = gatherDuration * scale;
        float throwTime = throwDuration * scale;
        float hold = Mathf.Max(0f, release - gather - throwTime);

        // Poses, built in world space from the skeleton's own axes.
        Vector3 right = transform.right, forward = transform.forward;
        Vector3 cup = rollPoint.position;
        Quaternion idleRotL = WorldRotation(leftHandTarget, idleLeft);
        Quaternion idleRotR = WorldRotation(rightHandTarget, idleRight);
        Pose cupLeft = new Pose(cup - right * cupGap * 0.5f, Quaternion.AngleAxis(-cupRoll, forward) * idleRotL);
        Pose cupRight = new Pose(cup + right * cupGap * 0.5f, Quaternion.AngleAxis(cupRoll, forward) * idleRotR);
        Vector3 thrown = cup + forward * throwReach;
        float halfOpen = cupGap * 0.5f + throwSpread;
        Pose throwLeft = new Pose(thrown - right * halfOpen, Quaternion.AngleAxis(-cupRoll * throwRollKept, forward) * idleRotL);
        Pose throwRight = new Pose(thrown + right * halfOpen, Quaternion.AngleAxis(cupRoll * throwRollKept, forward) * idleRotR);

        // 1. Gather.
        Pose fromLeft = WorldPose(leftHandTarget), fromRight = WorldPose(rightHandTarget);
        for (float t = 0f; t < gather; t += Time.deltaTime)
        {
            float k = Mathf.SmoothStep(0f, 1f, t / gather);
            SetWorldPose(leftHandTarget, Lerp(fromLeft, cupLeft, k));
            SetWorldPose(rightHandTarget, Lerp(fromRight, cupRight, k));
            yield return null;
        }

        // ...and hold, shaking the dice.
        for (float t = 0f; t < hold; t += Time.deltaTime)
        {
            Vector3 shake = Vector3.up * Mathf.Sin(t * shakeFrequency * 2f * Mathf.PI) * shakeAmplitude
                          + forward * Mathf.Sin(t * shakeFrequency * Mathf.PI) * shakeAmplitude * 0.5f;
            SetWorldPose(leftHandTarget, new Pose(cupLeft.position + shake, cupLeft.rotation));
            SetWorldPose(rightHandTarget, new Pose(cupRight.position + shake, cupRight.rotation));
            yield return null;
        }

        // 2. Throw: part and push forward, quick out of the hold and easing at the end. The dice leave here.
        fromLeft = WorldPose(leftHandTarget);
        fromRight = WorldPose(rightHandTarget);
        for (float t = 0f; t < throwTime; t += Time.deltaTime)
        {
            float u = t / throwTime;
            float k = 1f - (1f - u) * (1f - u);
            SetWorldPose(leftHandTarget, Lerp(fromLeft, throwLeft, k));
            SetWorldPose(rightHandTarget, Lerp(fromRight, throwRight, k));
            yield return null;
        }
        SetWorldPose(leftHandTarget, throwLeft);
        SetWorldPose(rightHandTarget, throwRight);

        // 3. Return to idle while the dice roll.
        fromLeft = LocalPose(leftHandTarget);
        fromRight = LocalPose(rightHandTarget);
        for (float t = 0f; t < returnDuration; t += Time.deltaTime)
        {
            float k = Mathf.SmoothStep(0f, 1f, t / returnDuration);
            SetLocalPose(leftHandTarget, Lerp(fromLeft, idleLeft, k));
            SetLocalPose(rightHandTarget, Lerp(fromRight, idleRight, k));
            yield return null;
        }
        ReturnToIdleNow();
        gesture = null;
    }

    static Pose Lerp(Pose a, Pose b, float k) =>
        new Pose(Vector3.Lerp(a.position, b.position, k), Quaternion.Slerp(a.rotation, b.rotation, k));

    static Pose LocalPose(Transform t) => new Pose(t.localPosition, t.localRotation);
    static Pose WorldPose(Transform t) => new Pose(t.position, t.rotation);

    static void SetLocalPose(Transform t, Pose p)
    {
        t.localPosition = p.position;
        t.localRotation = p.rotation;
    }

    static void SetWorldPose(Transform t, Pose p) => t.SetPositionAndRotation(p.position, p.rotation);

    static Quaternion WorldRotation(Transform t, Pose local) =>
        t.parent != null ? t.parent.rotation * local.rotation : local.rotation;
}
