using System.Linq;
using System.Collections;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;

namespace NightShiftJanitor.Tests
{
    public sealed class CharacterPresentationTests
    {
        [UnityTearDown] public IEnumerator ExitGameplay()
        {
            if(Application.isPlaying)yield return new ExitPlayMode();
            UnityEditor.SessionState.SetBool("NSJ.CampusArrivalTests",false);
        }
        [Test] public void PlayerCameraKeepsBodyVisibleAndHeadHidden()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            var player=Object.FindFirstObjectByType<PlayerController>();
            var body=player.GetComponentInChildren<ProceduralCharacterBody>();Assert.That(body,Is.Not.Null);
            var look=player.GetComponent<PlayerLook>();var camera=look.PlayerCamera.GetComponent<Camera>();
            Assert.That(camera.cullingMask&(1<<LayerMask.NameToLayer("FirstPersonHead")),Is.Zero);
            Assert.That(camera.cullingMask&(1<<LayerMask.NameToLayer("FirstPersonBody")),Is.Not.Zero);
            look.RestoreCameraPitch(90);Assert.That(look.CameraPitch,Is.EqualTo(75).Within(.001f));
        }
        [Test] public void IdleDoesNotMoveArmsOrLegs()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            foreach(var body in Object.FindObjectsByType<ProceduralCharacterBody>(FindObjectsSortMode.None))
            {
                var before=body.Bones.Select(b=>b.localRotation).ToArray();var hips=body.Bones[0].position;
                body.Animate();
                for(int i=4;i<16;i++)Assert.That(Quaternion.Angle(before[i],body.Bones[i].localRotation),Is.LessThan(.001f));
                Assert.That(body.Bones[0].position,Is.EqualTo(hips));
            }
        }
        [UnityTest] public IEnumerator SellerInteractionRemainsWired()
        {
            UnityEditor.SessionState.SetBool("NSJ.CampusArrivalTests",true);
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");yield return new EnterPlayMode();yield return null;
            PlayerDataManager.Instance.Data.run.campusArrivalSeen=true;
            var bootstrapper=Object.FindFirstObjectByType<NightShiftJanitor.Gameplay.TimeShift.DayBootstrapper>();
            typeof(NightShiftJanitor.Gameplay.TimeShift.DayBootstrapper).GetMethod("EnterGameplay",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
                .Invoke(bootstrapper,new object[]{false});
            Object.FindFirstObjectByType<CampusArrivalCutscene>()?.Abort();
            yield return null;
            VerifyLiveSellerInteraction();
        }
        private static void VerifyLiveSellerInteraction()
        {
            var station=Object.FindFirstObjectByType<ShopStation>();
            Assert.That(station,Is.Not.Null);Assert.That(station.ItemForSale,Is.Not.Null);
            Assert.That(station.ItemForSale.Length,Is.EqualTo(3));
            foreach(var item in station.ItemForSale)Assert.That(item,Is.Not.Null);
            Assert.That(station.GetComponent<Collider>(),Is.Not.Null);
            bool opened=false;System.Action<ShopStation> callback=s=>opened=s==station;
            ShopStation.OnShopOpened+=callback;
            try{station.Interact(null);Assert.That(opened,Is.True);}
            finally{ShopStation.OnShopOpened-=callback;}
            foreach(var ui in Object.FindObjectsByType<NightShiftJanitor.UI.ShopUIController>(FindObjectsSortMode.None))
                if(ui.IsOpen)ui.CloseForCancel();
            NightShiftJanitor.UI.PlayerDialogueUI.Current?.Clear();
        }
        [Test] public void RetiredCharactersAreNotDependenciesOfCurrentOrPrototypeScenes()
        {
            string[] retired={"Assets/_Project/Prefabs/Characters/billy-rig","Assets/_Project/Prefabs/Characters/lowpoly-character"};
            foreach(string folder in retired)Assert.That(UnityEditor.AssetDatabase.IsValidFolder(folder),Is.False,folder);
            foreach(string scene in new[]{"Assets/Scenes/MainScene.unity","Assets/Scenes/Prototypes/SampleScene.unity"})
                foreach(string dependency in UnityEditor.AssetDatabase.GetDependencies(scene,true))
                    foreach(string folder in retired)
                        Assert.That(dependency.StartsWith(folder+"/",System.StringComparison.Ordinal),Is.False,dependency);
            string prototype=System.IO.File.ReadAllText("Assets/Scenes/Prototypes/SampleScene.unity");
            foreach(string guid in new[]{"3fee574a14fbcb942a22e567c508e00e","8e155e3f8b3a2914fbb2196d4e52af38","ec3a5bdcb19047e47875bbfba15e6b9a"})
                StringAssert.DoesNotContain(guid,prototype);
        }
        [Test] public void PrototypeSceneHasNoMissingPrefabAssets()
        {
            var scene=EditorSceneManager.OpenPreviewScene("Assets/Scenes/Prototypes/SampleScene.unity");
            try
            {
                foreach(var root in scene.GetRootGameObjects())
                    foreach(var child in root.GetComponentsInChildren<Transform>(true))
                        Assert.That(UnityEditor.PrefabUtility.GetPrefabInstanceStatus(child.gameObject),
                            Is.Not.EqualTo(UnityEditor.PrefabInstanceStatus.MissingAsset),child.name);
            }
            finally{EditorSceneManager.ClosePreviewScene(scene);}
        }
    }
}
