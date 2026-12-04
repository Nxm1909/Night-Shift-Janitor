using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.Rendering.Editor
{
    public sealed class RoomIntroductionRevisionTests
    {
        GameObject root;
        SmillyFirstEntryEncounter encounter;
        PlayerController player;
        Camera view;
        LightSwitchInteract lightSwitch;
        static void Set(object o,string n,object v)=>o.GetType().GetField(n,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(o,v);
        static object Call(object o,string n,params object[] args)=>o.GetType().GetMethod(n,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(o,args);
        [SetUp] public void Setup()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            root=new GameObject("Room revision test");root.SetActive(false);
            encounter=root.AddComponent<SmillyFirstEntryEncounter>();
            // RequireComponent normally adds this with the encounter; never create a second room collider.
            var room=root.GetComponent<BoxCollider>()??root.AddComponent<BoxCollider>();room.isTrigger=true;room.center=Vector3.up*2;room.size=new Vector3(20,4,12);
            player=new GameObject("Player").AddComponent<PlayerController>();player.transform.SetParent(root.transform);player.transform.position=new Vector3(0,1,0);
            view=new GameObject("Camera").AddComponent<Camera>();view.transform.SetParent(player.transform);view.transform.localPosition=Vector3.up*.8f;
            lightSwitch=new GameObject("Switch").AddComponent<LightSwitchInteract>();lightSwitch.transform.SetParent(root.transform);lightSwitch.transform.position=new Vector3(9,1.8f,4);lightSwitch.transform.rotation=Quaternion.LookRotation(Vector3.left);
            Set(encounter,"classroomPlayer",player);Set(encounter,"classroomCamera",view);Set(encounter,"classroomSwitch",lightSwitch);Set(encounter,"_classroom",room);
            root.SetActive(true);Physics.SyncTransforms();
        }
        [TearDown] public void Cleanup()=>Object.DestroyImmediate(root);
        [Test] public void LookingAtSwitchInsideRoomDoesNotRequireOldApproachLane()
        {
            player.transform.position=lightSwitch.transform.position+Vector3.left*1.1f-Vector3.up*.8f;
            Physics.SyncTransforms();
            view.transform.LookAt(lightSwitch.transform.position);
            Assert.That((bool)Call(encounter,"PlayerHasReachedSwitch"),Is.True);
            view.transform.rotation=Quaternion.LookRotation(-view.transform.forward);
            Assert.That((bool)Call(encounter,"PlayerHasReachedSwitch"),Is.False);
            player.transform.position=new Vector3(11,1,4);view.transform.LookAt(lightSwitch.transform.position);
            Assert.That((bool)Call(encounter,"PlayerHasReachedSwitch"),Is.False);
        }
        [Test] public void ArrivalAnchorsStayInsideRoomAndIgnoreEntryHeading()
        {
            var left=(Vector3)Call(encounter,"ArrivalLookPoint",-1f);var right=(Vector3)Call(encounter,"ArrivalLookPoint",1f);
            view.transform.rotation=Quaternion.Euler(0,137,0);
            Assert.That(Vector3.Distance(left,(Vector3)Call(encounter,"ArrivalLookPoint",-1f)),Is.LessThan(.001f));
            Assert.That(Vector3.Distance(right,(Vector3)Call(encounter,"ArrivalLookPoint",1f)),Is.LessThan(.001f));
            Assert.That(root.GetComponent<BoxCollider>().bounds.Contains(left),Is.True);
            Assert.That(root.GetComponent<BoxCollider>().bounds.Contains(right),Is.True);
            Assert.That(Vector3.Distance(left,right),Is.GreaterThan(8));
        }
        [Test] public void PuddleArtworkScaleRepeatsInRequestedRange()
        {
            var type=typeof(DayBootstrapper).Assembly.GetType("NightShiftJanitor.Gameplay.DailyPuddleTaskSetup");
            var sample=type.GetMethod("RandomArtworkScale",BindingFlags.Static|BindingFlags.NonPublic);
            var a=new System.Random(42);var b=new System.Random(42);
            for(int i=0;i<100;i++)
            {
                float scale=(float)sample.Invoke(null,new object[]{a});
                Assert.That(scale,Is.InRange(.3f,.5f));Assert.That(scale,Is.EqualTo((float)sample.Invoke(null,new object[]{b})));
            }
        }
    }
}
