using DicePoker.Unity;
using UnityEngine;

/// <summary>
/// Sets up a Dice Poker table: the game, the 3D table and the HUD.
///
/// When you press Play in a scene that has the table model (a GameObject named <see cref="TableObjectName"/>) but no
/// Dice Poker objects yet, this builds them automatically, so the game is playable with no scene changes. To keep the
/// objects in the scene (and tweak them in the Inspector), use Tools ▸ Dice Poker ▸ Add To Open Scene; once they're
/// in the scene, nothing is built at runtime.
/// </summary>
public static class DicePokerBootstrap
{
    public const string TableObjectName = "tablee";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoSetUp()
    {
        if (Object.FindAnyObjectByType<DicePokerGame>() != null) return;
        var table = GameObject.Find(TableObjectName);
        if (table == null) return;
        var assets = DicePokerAssets.Load();
        if (assets == null)
        {
            Debug.LogWarning("Dice Poker: found the table but no Resources/" + DicePokerAssets.ResourcePath + " asset, so the game wasn't set up.");
            return;
        }
        Create(table, assets);
    }

    /// <summary>Builds the Dice Poker objects for <paramref name="table"/>. Works in Play mode and in the Editor.</summary>
    public static GameObject Create(GameObject table, DicePokerAssets assets)
    {
        var root = new GameObject("Dice Poker");
        root.SetActive(false); // configure everything before any Awake runs

        var anchor = new GameObject("Table Top").transform;
        anchor.SetParent(root.transform, false);
        PlaceOnTable(anchor, table);

        var game = root.AddComponent<DicePokerGame>();
        var tableView = root.AddComponent<DicePokerTable>();
        tableView.Configure(game, assets, anchor, Object.FindAnyObjectByType<CameraViewController>());
        var hud = root.AddComponent<DicePokerHud>();
        hud.Configure(game, tableView);

        root.SetActive(true);
        return root;
    }

    /// <summary>
    /// Puts <paramref name="anchor"/> in the middle of the table's top surface, facing away from the main camera
    /// (so +Z runs from the player toward the computer).
    /// </summary>
    public static void PlaceOnTable(Transform anchor, GameObject table)
    {
        var renderers = table.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
        {
            anchor.SetPositionAndRotation(table.transform.position, table.transform.rotation);
            return;
        }
        var bounds = renderers[0].bounds;
        foreach (var r in renderers) bounds.Encapsulate(r.bounds);
        var top = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);

        Vector3 forward = table.transform.forward;
        var cam = Camera.main;
        if (cam != null)
        {
            var toTable = top - cam.transform.position;
            toTable.y = 0f;
            if (toTable.sqrMagnitude > 1e-4f) forward = toTable;
        }
        forward.y = 0f;
        // Square up with the world axes when the camera is close to looking straight down one.
        float yaw = Mathf.Round(Quaternion.LookRotation(forward.normalized, Vector3.up).eulerAngles.y / 90f) * 90f;
        anchor.SetPositionAndRotation(top, Quaternion.Euler(0f, yaw, 0f));
    }
}
