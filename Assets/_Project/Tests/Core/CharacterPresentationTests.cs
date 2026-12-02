using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;

namespace NightShiftJanitor.Tests
{
    public sealed class CharacterPresentationTests
    {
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
        [Test] public void SellerInteractionRemainsWired()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");var station=Object.FindFirstObjectByType<ShopStation>();
            Assert.That(station,Is.Not.Null);Assert.That(station.ItemForSale.Length,Is.EqualTo(3));Assert.That(station.ItemForSale.All(i=>i!=null),Is.True);
            Assert.That(station.GetComponent<Collider>(),Is.Not.Null);
            bool opened=false;System.Action<ShopStation> callback=s=>opened=s==station;
            ShopStation.OnShopOpened+=callback;try{station.Interact(null);Assert.That(opened,Is.True);}finally{ShopStation.OnShopOpened-=callback;}
        }
    }
}