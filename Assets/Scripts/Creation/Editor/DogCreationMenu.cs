// 6일차: 지금 연 씬에 보호자 생성 화면(DogCreationUI)을 넣는 메뉴. 씬 저장은 직접 (Ctrl+S).
using MyLittleAngel.Creation.UI;
using UnityEditor;
using UnityEngine;

namespace MyLittleAngel.Creation.EditorTools
{
    public static class DogCreationMenu
    {
        [MenuItem("Tools/Dog Creation/생성 화면 추가 (현재 씬)")]
        static void AddToScene()
        {
            var existing = Object.FindAnyObjectByType<DogCreationUI>(FindObjectsInactive.Include);
            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                EditorUtility.DisplayDialog("생성 화면", $"이미 있음: {existing.gameObject.name}", "확인");
                return;
            }
            var go = new GameObject("DogCreationUI");
            go.AddComponent<DogCreationUI>();
            Undo.RegisterCreatedObjectUndo(go, "생성 화면 추가");
            Selection.activeGameObject = go;
            Debug.Log("[DogCreationMenu] DogCreationUI 추가. Play를 누르면 가짜 시험 모드로 생성 화면이 열림 (씬 저장은 직접)");
        }

        [MenuItem("Tools/Dog Creation/가짜 시험 job 폴더 열기")]
        static void OpenFakeJobs()
        {
            var dir = System.IO.Path.Combine(DogCreationFlow.DefaultFakeBaseDir, "dogs");
            System.IO.Directory.CreateDirectory(dir);
            EditorUtility.RevealInFinder(dir);
        }
    }
}
