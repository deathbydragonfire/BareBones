using DicePoker.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Tools ▸ Dice Poker ▸ Add To Open Scene: puts the Dice Poker objects in the scene so they can be edited.</summary>
public static class DicePokerSetupMenu
{
    [MenuItem("Tools/Dice Poker/Add To Open Scene")]
    static void AddToScene()
    {
        if (Object.FindAnyObjectByType<DicePokerGame>() != null)
        {
            EditorUtility.DisplayDialog("Dice Poker", "This scene already has a Dice Poker game.", "OK");
            return;
        }
        var table = GameObject.Find(DicePokerBootstrap.TableObjectName);
        if (table == null)
        {
            EditorUtility.DisplayDialog("Dice Poker", $"Couldn't find the table (a GameObject named \"{DicePokerBootstrap.TableObjectName}\").", "OK");
            return;
        }
        var assets = DicePokerAssets.Load();
        if (assets == null)
        {
            EditorUtility.DisplayDialog("Dice Poker", "Missing Resources/" + DicePokerAssets.ResourcePath + ".", "OK");
            return;
        }
        var root = DicePokerBootstrap.Create(table, assets);
        Undo.RegisterCreatedObjectUndo(root, "Add Dice Poker");
        Selection.activeGameObject = root;
        EditorSceneManager.MarkSceneDirty(root.scene);
    }
}
