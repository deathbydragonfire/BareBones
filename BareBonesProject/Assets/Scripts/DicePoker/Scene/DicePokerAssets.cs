using UnityEngine;

/// <summary>
/// The prefabs the Dice Poker table needs. One lives at Resources/DicePokerAssets so the game can set itself up
/// in a scene that has a table but no Dice Poker objects yet (see <see cref="DicePokerBootstrap"/>).
/// </summary>
[CreateAssetMenu(menuName = "Dice Poker/Assets", fileName = "DicePokerAssets")]
public class DicePokerAssets : ScriptableObject
{
    public const string ResourcePath = "DicePokerAssets";

    [Tooltip("The die prefab, with a DieView on its root.")]
    public GameObject diePrefab;
    [Tooltip("One coin, used to build the stacks and the pot. Optional.")]
    public GameObject coinPrefab;

    public static DicePokerAssets Load() => Resources.Load<DicePokerAssets>(ResourcePath);
}
