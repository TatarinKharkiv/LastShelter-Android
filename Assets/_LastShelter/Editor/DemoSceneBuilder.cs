using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LastShelter
{
    public static class DemoSceneBuilder
    {
        [MenuItem("Last Shelter/Create Inventory Demo Scene")]
        public static void Create()
        {
            // В batchmode (облачная сборка) диалоги не показываем — работаем без вопросов.
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            const string path = "Assets/_LastShelter/Scenes/InventoryDemo.unity";
            if (File.Exists(path) && !Application.isBatchMode && !EditorUtility.DisplayDialog("Проверочная сцена", "Перезаписать существующую сцену?", "Да", "Отмена")) return;
            Directory.CreateDirectory("Assets/_LastShelter/Scenes");
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Inventory Demo").AddComponent<InventoryDemo>();
            EditorSceneManager.SaveScene(scene, path);
            // Shader.Find в runtime работает только если шейдер включён в Always Included Shaders,
            // иначе Unity вырезает его из сборки. Добавляем все варианты, которые есть в проекте.
            var settings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            var graphics = settings.Length > 0 ? new SerializedObject(settings[0]) : null;
            var always = graphics?.FindProperty("m_AlwaysIncludedShaders");
            if (always != null)
            {
                foreach (string shaderName in new[] { "Universal Render Pipeline/Lit", "Standard", "Sprites/Default" })
                {
                    Shader shader = Shader.Find(shaderName);
                    if (shader == null) continue;
                    bool exists = false;
                    for (int i = 0; i < always.arraySize; i++)
                        if (always.GetArrayElementAtIndex(i).objectReferenceValue == shader) { exists = true; break; }
                    if (!exists)
                    {
                        int index = always.arraySize;
                        always.InsertArrayElementAtIndex(index);
                        always.GetArrayElementAtIndex(index).objectReferenceValue = shader;
                    }
                }
                graphics.ApplyModifiedProperties();
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(path, true) };
            AssetDatabase.Refresh();
            if (!Application.isBatchMode) Selection.activeGameObject = GameObject.Find("Inventory Demo");
        }
    }
}
