using UnityEngine;
using UnityEngine.Animations.Rigging;

/// <summary>
/// Opens and closes the skeleton's jaw. Drives an Override Transform constraint (Pivot space)
/// in the IK rig, so the jaw is evaluated with the rest of the rig in Play mode and in the
/// Edit-mode live preview.
/// </summary>
[ExecuteAlways]
public class SkeletonJaw : MonoBehaviour
{
    [Tooltip("Override Transform constraint on DEF-Jaw, Space = Pivot (adds rotation on top of the pose).")]
    [SerializeField] OverrideTransform jawConstraint;

    [Tooltip("0 = closed, 1 = fully open.")]
    [Range(0f, 1f)] public float open;

    [Tooltip("Jaw rotation in degrees at open = 1.")]
    [SerializeField] float maxOpenAngle = 30f;

    [Tooltip("Hinge axis in the jaw bone's local space. Positive rotation opens the mouth.")]
    [SerializeField] Vector3 hingeAxis = Vector3.right;

    void OnValidate() => Apply();
    void Update() => Apply();

    void Apply()
    {
        if (jawConstraint == null) return;

        Vector3 euler = Quaternion.AngleAxis(Mathf.Clamp01(open) * maxOpenAngle, hingeAxis.normalized).eulerAngles;
        var data = jawConstraint.data;
        if (data.rotation == euler) return;
        data.rotation = euler;
        jawConstraint.data = data;
    }
}
