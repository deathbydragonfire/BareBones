using System;
using System.Collections;
using UnityEngine;

namespace DicePoker.Unity
{
    /// <summary>
    /// One die on the table. It never picks a number: the game's RNG does, and this only shows it.
    ///
    /// <see cref="Roll"/> plays a short, purely cosmetic tumble (hop, spin, a couple of bounces) and settles with the
    /// requested face up. <see cref="Throw"/> does the same as a throw: the die is picked up, flies in from off the
    /// table, bounces and skids to a landing spot, and then slides to its rest position. No physics is involved; the
    /// animation's own randomness (spin axis, final yaw) uses UnityEngine.Random and never touches the game's dice RNG.
    ///
    /// Put this on the root of the die prefab. The mesh lives on a child (<see cref="model"/>) that's centered on the
    /// root, so rotating the root turns the die in place.
    /// </summary>
    [DisallowMultipleComponent]
    public class DieView : MonoBehaviour
    {
        [Tooltip("The child holding the die mesh. Re-centered on this object at load, whatever the mesh's own pivot.")]
        [SerializeField] Transform model;

        [Tooltip("For each value 1..6, the direction (in this object's local space, with the model unrotated) its face points.")]
        [SerializeField] Vector3[] faceNormals =
        {
            Vector3.up,      // 1
            Vector3.forward, // 2
            Vector3.left,    // 3
            Vector3.right,   // 4
            Vector3.back,    // 5
            Vector3.down,    // 6
        };

        [Header("Roll animation")]
        [Tooltip("Length of a roll, in seconds. Each roll varies by ±15%.")]
        [SerializeField] float rollDuration = 0.9f;
        [Tooltip("Height of the first hop, in the parent's units.")]
        [SerializeField] float hopHeight = 0.12f;
        [Tooltip("Spin speed at the start of a roll, in degrees per second.")]
        [SerializeField] Vector2 spinSpeedRange = new Vector2(900f, 1500f);
        [Tooltip("Share of the roll, at the end, spent easing into the final face.")]
        [SerializeField, Range(0.1f, 0.8f)] float settleShare = 0.35f;
        [Tooltip("Random turn about the vertical when the die comes to rest, in degrees either way. " +
                 "The die keeps the yaw it was placed with, plus this.")]
        [SerializeField, Range(0f, 45f)] float restYawJitter = 12f;
        [Tooltip("How quickly the die slides to a new rest position (see SetRestPosition), per second.")]
        [SerializeField] float slideSharpness = 7f;

        [Header("Throw animation")]
        [Tooltip("Length of a throw, from leaving the hand to coming to rest, in seconds. Each throw varies by ±15%.")]
        [SerializeField] float throwDuration = 1.1f;
        [Tooltip("Seconds to pick a die up off the table before it is thrown again.")]
        [SerializeField] float pickUpDuration = 0.25f;
        [Tooltip("Height of the first bounce after the die hits the table, in the parent's units.")]
        [SerializeField] float throwBounceHeight = 0.09f;
        [Tooltip("Share of the throw spent in the air before the first hit.")]
        [SerializeField, Range(0.1f, 0.6f)] float flightShare = 0.3f;

        [Header("Hidden look")]
        [Tooltip("Colour of a hidden die: no pips, so its face can't be read.")]
        [SerializeField] Color hiddenColor = new Color(0.16f, 0.12f, 0.09f);

        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        Vector3 restPosition;
        float baseYaw;
        Coroutine rolling;
        MaterialPropertyBlock hiddenBlock;
        bool offTable;
        bool held;

        /// <summary>The value currently shown (or being rolled to). 0 before anything is shown.</summary>
        public int Value { get; private set; }
        public bool IsRolling => rolling != null;
        /// <summary>True when a throw has landed and the die is waiting where it landed for <see cref="Release"/>.</summary>
        public bool IsHeld => held;
        /// <summary>True while the die is drawn blank (see <see cref="SetHidden"/>).</summary>
        public bool IsHidden { get; private set; }
        /// <summary>Fired when a roll finishes, with the value now face up.</summary>
        public event Action<DieView, int> RollFinished;

        void Awake()
        {
            CenterModel();
            restPosition = transform.localPosition;
            baseYaw = transform.localEulerAngles.y;
        }

        void Update()
        {
            // Between rolls, glide to the rest position (after a throw lands, or when a die is locked and slides forward).
            if (IsRolling || offTable || held) return;
            float k = 1f - Mathf.Exp(-slideSharpness * Time.deltaTime);
            transform.localPosition = Vector3.Lerp(transform.localPosition, restPosition, k);
        }

        /// <summary>Puts the die at a rest position with a base yaw (degrees about the vertical), at once.</summary>
        public void Place(Vector3 localPosition, float yaw)
        {
            StopRoll();
            restPosition = localPosition;
            baseYaw = yaw;
            transform.localPosition = localPosition;
            transform.localRotation = Quaternion.AngleAxis(yaw, Vector3.up);
        }

        /// <summary>
        /// Where the die rests between rolls, in the parent's space. Rolls hop up from and land back here.
        /// With <paramref name="moveNow"/> false the die slides there smoothly.
        /// </summary>
        public void SetRestPosition(Vector3 localPosition, bool moveNow = true)
        {
            restPosition = localPosition;
            if (moveNow && !IsRolling) transform.localPosition = localPosition;
        }

        /// <summary>
        /// Draws the die blank (no pips) so its face can't be read, or normally again. Used for the opponent's
        /// unseen dice. It changes only the look; the die's value is whatever it was last given.
        /// </summary>
        public void SetHidden(bool hidden)
        {
            IsHidden = hidden;
            if (model == null) return;
            var renderer = model.GetComponent<Renderer>();
            if (renderer == null) return;
            if (!hidden)
            {
                renderer.SetPropertyBlock(null);
                return;
            }
            hiddenBlock ??= new MaterialPropertyBlock();
            hiddenBlock.SetTexture(BaseMapId, Texture2D.whiteTexture);
            hiddenBlock.SetColor(BaseColorId, hiddenColor);
            renderer.SetPropertyBlock(hiddenBlock);
        }

        /// <summary>Shows <paramref name="value"/> face up at once, with no animation.</summary>
        public void ShowValue(int value)
        {
            StopRoll();
            Value = CheckValue(value);
            SetVisible(true);
            transform.localPosition = restPosition;
            transform.localRotation = RestRotation(value, RandomYawJitter());
        }

        /// <summary>
        /// Tumbles the die and settles it with <paramref name="value"/> face up. The value must come from the game's
        /// state; this never decides it. Calling again mid-roll restarts the roll toward the new value.
        /// </summary>
        /// <param name="delay">Seconds to wait before starting, to stagger a row of dice.</param>
        public void Roll(int value, float delay = 0f, Action<DieView> onFinished = null)
        {
            StopRoll();
            Value = CheckValue(value);
            rolling = StartCoroutine(RollRoutine(value, delay, onFinished));
        }

        /// <summary>
        /// Throws the die: it's picked up (if it's on the table), flies in from <paramref name="from"/> (off the table,
        /// in the parent's space), bounces and skids to a stop at <paramref name="landing"/> with <paramref name="value"/>
        /// face up, then slides to its rest position. The value must come from the game's state; this never decides it.
        /// </summary>
        /// <param name="delay">Seconds to wait, after the pick-up, before this die leaves the hand.</param>
        public void Throw(int value, Vector3 from, Vector3 landing, float delay = 0f, Action<DieView> onFinished = null)
        {
            StopRoll();
            Value = CheckValue(value);
            rolling = StartCoroutine(ThrowRoutine(value, from, landing, delay, onFinished));
        }

        /// <summary>Lets a thrown die that has landed slide to its rest position.</summary>
        public void Release() => held = false;

        /// <summary>Puts the die out of sight, off the table at <paramref name="localPosition"/>, until it's next thrown.</summary>
        public void PutAway(Vector3 localPosition)
        {
            StopRoll();
            transform.localPosition = localPosition;
            SetVisible(false);
        }

        /// <summary>Ends any roll now, snapping to the target face.</summary>
        public void FinishRollNow()
        {
            if (!IsRolling) return;
            StopRoll();
            SetVisible(true);
            transform.localPosition = restPosition;
            transform.localRotation = RestRotation(Value, RandomYawJitter());
            RollFinished?.Invoke(this, Value);
        }

        /// <summary>Which value is face up right now, judged from the current rotation. Mainly for tests and debugging.</summary>
        public int TopValue()
        {
            Vector3 up = transform.parent != null ? transform.parent.up : Vector3.up;
            int best = 1;
            float bestDot = float.NegativeInfinity;
            for (int v = 1; v <= 6; v++)
            {
                float d = Vector3.Dot(transform.TransformDirection(faceNormals[v - 1]), up);
                if (d > bestDot)
                {
                    bestDot = d;
                    best = v;
                }
            }
            return best;
        }

        /// <summary>The local rotation that puts <paramref name="value"/> face up, turned <paramref name="yaw"/> degrees about the vertical.</summary>
        public Quaternion RestRotation(int value, float yaw = 0f)
        {
            var faceUp = Quaternion.FromToRotation(faceNormals[CheckValue(value) - 1], Vector3.up);
            return Quaternion.AngleAxis(baseYaw + yaw, Vector3.up) * faceUp;
        }

        /// <summary>Moves the model child so the mesh's center sits on this object's origin.</summary>
        [ContextMenu("Center Model")]
        public void CenterModel()
        {
            if (model == null) return;
            var filter = model.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return;
            model.localRotation = Quaternion.identity;
            model.localPosition = -Vector3.Scale(filter.sharedMesh.bounds.center, model.localScale);
        }

        // ---------------------------------------------------------------- animation

        IEnumerator RollRoutine(int value, float delay, Action<DieView> onFinished)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);

            float duration = Mathf.Max(0.05f, rollDuration * UnityEngine.Random.Range(0.85f, 1.15f));
            Quaternion target = RestRotation(value, RandomYawJitter());
            Vector3 spinAxis = UnityEngine.Random.onUnitSphere;
            float spinSpeed = UnityEngine.Random.Range(spinSpeedRange.x, spinSpeedRange.y);
            Quaternion tumble = transform.localRotation;

            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                float u = t / duration;
                // Spin slows to a stop; meanwhile the rotation eases into the target face over the last part of the roll.
                float speed = spinSpeed * (1f - u) * (1f - u);
                tumble = Quaternion.AngleAxis(speed * Time.deltaTime, spinAxis) * tumble;
                float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f - settleShare, 1f, u));
                transform.localRotation = Quaternion.Slerp(tumble, target, settle);
                transform.localPosition = restPosition + Vector3.up * (hopHeight * BounceHeight(u));
                yield return null;
            }

            transform.localPosition = restPosition;
            transform.localRotation = target;
            rolling = null;
            onFinished?.Invoke(this);
            RollFinished?.Invoke(this, value);
        }

        IEnumerator ThrowRoutine(int value, Vector3 from, Vector3 landing, float delay, Action<DieView> onFinished)
        {
            // Pick the die up off the table: it lifts and goes back to the thrower's hand.
            if (!offTable)
            {
                Vector3 start = transform.localPosition;
                for (float t = 0f; t < pickUpDuration; t += Time.deltaTime)
                {
                    float u = Mathf.SmoothStep(0f, 1f, t / pickUpDuration);
                    transform.localPosition = Vector3.Lerp(start, from, u) + Vector3.up * (0.08f * Mathf.Sin(u * Mathf.PI));
                    yield return null;
                }
            }
            SetVisible(false);
            transform.localPosition = from;
            if (delay > 0f) yield return new WaitForSeconds(delay);
            SetVisible(true);

            float duration = Mathf.Max(0.05f, throwDuration * UnityEngine.Random.Range(0.85f, 1.15f));
            Quaternion target = RestRotation(value, RandomYawJitter());
            Vector3 spinAxis = UnityEngine.Random.onUnitSphere;
            float spinSpeed = UnityEngine.Random.Range(spinSpeedRange.x, spinSpeedRange.y) * 1.4f;
            Quaternion tumble = UnityEngine.Random.rotationUniform;
            float floor = landing.y;
            // Where along the way it first hits the table: most of the distance is covered in the air.
            const float hitAt = 0.7f;

            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                float u = t / duration;
                // Across the table: fast in the air, then bouncing and skidding to a stop.
                float along = u < flightShare
                    ? hitAt * (u / flightShare)
                    : hitAt + (1f - hitAt) * (1f - Mathf.Pow(1f - (u - flightShare) / (1f - flightShare), 2f));
                Vector3 flat = Vector3.Lerp(from, landing, along);
                float height = u < flightShare
                    ? Mathf.Lerp(from.y - floor, 0f, Mathf.Pow(u / flightShare, 1.6f))
                    : throwBounceHeight * ThrowBounces(Mathf.InverseLerp(flightShare, 1f, u));
                transform.localPosition = new Vector3(flat.x, floor + height, flat.z);

                float speed = spinSpeed * (1f - u) * (1f - u);
                tumble = Quaternion.AngleAxis(speed * Time.deltaTime, spinAxis) * tumble;
                float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f - settleShare, 1f, u));
                transform.localRotation = Quaternion.Slerp(tumble, target, settle);
                yield return null;
            }

            transform.localPosition = landing;
            transform.localRotation = target;
            rolling = null;
            // It stays where it landed until Release(); then Update() slides it to its rest position.
            held = true;
            onFinished?.Invoke(this);
            RollFinished?.Invoke(this, value);
        }

        /// <summary>Bounces after the first hit, smaller each time, as a 0..1 height over 0..1 of the time on the table.</summary>
        static float ThrowBounces(float u)
        {
            float Arc(float from, float to, float height)
            {
                float x = Mathf.InverseLerp(from, to, u);
                return 4f * x * (1f - x) * height;
            }
            if (u < 0.38f) return Arc(0f, 0.38f, 1f);
            if (u < 0.62f) return Arc(0.38f, 0.62f, 0.35f);
            if (u < 0.76f) return Arc(0.62f, 0.76f, 0.1f);
            return 0f;
        }

        void SetVisible(bool visible)
        {
            offTable = !visible;
            if (model != null) model.gameObject.SetActive(visible);
        }

        /// <summary>A hop and two smaller bounces, as a 0..1 height over the roll's 0..1 progress.</summary>
        static float BounceHeight(float u)
        {
            float Arc(float from, float to, float height)
            {
                float x = Mathf.InverseLerp(from, to, u);
                return 4f * x * (1f - x) * height;
            }
            if (u < 0.5f) return Arc(0f, 0.5f, 1f);
            if (u < 0.78f) return Arc(0.5f, 0.78f, 0.28f);
            if (u < 0.92f) return Arc(0.78f, 0.92f, 0.07f);
            return 0f;
        }

        float RandomYawJitter() => UnityEngine.Random.Range(-restYawJitter, restYawJitter);

        void StopRoll()
        {
            held = false;
            if (rolling == null) return;
            StopCoroutine(rolling);
            rolling = null;
        }

        static int CheckValue(int value)
        {
            if (value < 1 || value > 6) throw new ArgumentOutOfRangeException(nameof(value), value, "A die shows 1 to 6.");
            return value;
        }

        void OnDisable()
        {
            // Never leave a die hanging mid-air.
            if (IsRolling) FinishRollNow();
        }

        void OnValidate()
        {
            if (faceNormals == null || faceNormals.Length != 6)
                Debug.LogWarning($"{name}: DieView needs exactly 6 face normals (for values 1..6).", this);
        }
    }
}
