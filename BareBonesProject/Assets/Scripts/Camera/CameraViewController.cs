using Unity.Cinemachine;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Switches between the scene's Cinemachine views by raising the chosen camera's priority.
/// The CinemachineBrain on the Main Camera blends between them.
/// </summary>
public class CameraViewController : MonoBehaviour
{
    public enum View { Wide, Opponent, TableTop }

    [SerializeField] CinemachineCamera wideCamera;
    [SerializeField] CinemachineCamera opponentCamera;
    [SerializeField] CinemachineCamera tableTopCamera;

    [SerializeField] View startView = View.Wide;
    [Tooltip("Press 1 / 2 / 3 to switch Wide / Opponent / TableTop. For testing.")]
    [SerializeField] bool debugKeys = true;

    const int LivePriority = 10;
    const int IdlePriority = 0;

    public View CurrentView { get; private set; }

    void Start() => SetView(startView);

    public void SetView(View view)
    {
        CurrentView = view;
        Apply(wideCamera, view == View.Wide);
        Apply(opponentCamera, view == View.Opponent);
        Apply(tableTopCamera, view == View.TableTop);
    }

    public void ShowWide() => SetView(View.Wide);
    public void ShowOpponent() => SetView(View.Opponent);
    public void ShowTableTop() => SetView(View.TableTop);

    static void Apply(CinemachineCamera cam, bool live)
    {
        if (cam != null)
            cam.Priority.Value = live ? LivePriority : IdlePriority;
    }

#if ENABLE_INPUT_SYSTEM
    void Update()
    {
        if (!debugKeys || Keyboard.current == null)
            return;
        if (Keyboard.current.digit1Key.wasPressedThisFrame) ShowWide();
        else if (Keyboard.current.digit2Key.wasPressedThisFrame) ShowOpponent();
        else if (Keyboard.current.digit3Key.wasPressedThisFrame) ShowTableTop();
    }
#endif
}
