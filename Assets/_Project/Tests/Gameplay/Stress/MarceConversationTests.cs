using System.Collections;
using System.Linq;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class MarceConversationTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static object Get(object o,string n)=>o.GetType().GetField(n,Private).GetValue(o);
        static void Set(object o,string n,object v)=>o.GetType().GetField(n,Private).SetValue(o,v);
        static object Call(object o,string n,params object[] values)=>o.GetType().GetMethod(n,Private).Invoke(o,values);
        [UnitySetUp] public IEnumerator StartShift()
        {
            SessionState.SetBool("NSJ.CampusArrivalTests",true);EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");yield return new EnterPlayMode();yield return null;
            PlayerDataManager.Instance.Data.run.campusArrivalSeen=true;
            var game=Object.FindFirstObjectByType<DayBootstrapper>();Call(game,"EnterGameplay",false);
            Object.FindFirstObjectByType<CampusArrivalCutscene>()?.Abort();
            var shift=Object.FindFirstObjectByType<ShiftTimeManager>();Set(shift,"_phase",ShiftPhase.PREPARING);shift.TryStartShift();
            Object.FindFirstObjectByType<AbnormalEventDirector>()?.SetGameplayPaused(true);
            Object.FindFirstObjectByType<SmillyFirstEntryEncounter>().enabled=false;
            var marce=Object.FindFirstObjectByType<MarceClassroomEncounter>();marce.ResetEncounter();PlayerDataManager.Instance.Data.run.marceIntroductionComplete=true;
            yield return null;
        }
        [UnityTearDown] public IEnumerator Stop()
        {Time.timeScale=1;if(Application.isPlaying)yield return new ExitPlayMode();SessionState.SetBool("NSJ.CampusArrivalTests",false);}
        [UnityTest] public IEnumerator RefusalUsesChoicesHidesHotbarWalksOutAndFreezesClock()
        {
            var marce=PrepareInvitation();var player=InventorySystem.Instance.GetComponent<PlayerController>();var shift=Object.FindFirstObjectByType<ShiftTimeManager>();
            foreach(var door in Object.FindObjectsByType<ClassroomHidingDoor>(FindObjectsSortMode.None))
                if((bool)door.GetType().GetProperty("IsPrimaryLeaf",Private).GetValue(door)&&(bool)door.GetType().GetProperty("HasPairedLeaf",Private).GetValue(door))Call(door,"SetBothOpen",false);
            int before=PlayerDataManager.Instance.Data.run.marceDeclinedVisits;
            marce.Interact(player.gameObject);yield return Choices();
            Assert.That(PlayerDialogueUI.Current.ChoiceCount,Is.EqualTo(2));Assert.That(player.HasScriptedControls,Is.True);
            var buttons=PlayerDialogueUI.Current.GetComponentsInChildren<UnityEngine.UI.Button>();
            Assert.That(buttons.Length,Is.EqualTo(2));
            Assert.That(buttons[0].GetComponent<UnityEngine.UI.Image>().color,Is.EqualTo(buttons[1].GetComponent<UnityEngine.UI.Image>().color));
            Assert.That(buttons.All(b=>b.transition==UnityEngine.UI.Selectable.Transition.None),Is.True);
            Assert.That(buttons[0].GetComponent<UnityEngine.UI.Outline>().enabled,Is.True);
            Assert.That(buttons[1].GetComponent<UnityEngine.UI.Outline>().enabled,Is.False);
            UnityEngine.EventSystems.ExecuteEvents.Execute(buttons[1].gameObject,
                new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current),UnityEngine.EventSystems.ExecuteEvents.pointerEnterHandler);
            Assert.That(buttons[0].GetComponent<UnityEngine.UI.Outline>().enabled,Is.False);
            Assert.That(buttons[1].GetComponent<UnityEngine.UI.Outline>().enabled,Is.True);
            var hotbar=Object.FindFirstObjectByType<HotbarUI>();Assert.That(hotbar,Is.Not.Null,"Active hotbar");Assert.That(hotbar.GetComponent<CanvasGroup>(),Is.Not.Null,"Hotbar visibility scope");Assert.That(hotbar.GetComponent<CanvasGroup>().alpha,Is.Zero);
            yield return CaptureUI("NSJ_Marce_Choices_WhiteBorder.png");
            PlayerDialogueUI.Current.SelectChoice(1);yield return Departure(marce);
            Assert.That(PlayerDataManager.Instance.Data.run.marceDeclinedVisits,Is.EqualTo(before+1));
            float start=shift.ElapsedShiftSeconds;var actor=(GameObject)Get(marce,"_marce");Assert.That(actor,Is.Not.Null);
            var bear=actor.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Hmb");Assert.That(bear.gameObject.activeSelf,Is.True);
            float walkDeadline=Time.realtimeSinceStartup+4;while(!actor.GetComponent<MarceExitWalk>()&&Time.realtimeSinceStartup<walkDeadline)yield return null;
            var walk=actor.GetComponent<MarceExitWalk>();Assert.That(walk,Is.Not.Null,"Marce starts walking toward the closed door");Assert.That(walk.HasLegRig,Is.True);
            var exitDoor=(ClassroomHidingDoor)Get(marce,"_departureDoor");Assert.That(exitDoor,Is.Not.Null);
            Assert.That((bool)exitDoor.GetType().GetProperty("IsOpen",Private).GetValue(exitDoor),Is.False,"A closed door stays shut while Marce is far away.");
            Assert.That(bear.parent.name,Is.EqualTo("YMr Spine1"));
            Vector3 heldPosition=bear.localPosition;
            Vector3 position=actor.transform.position;yield return Seconds(.7f);Assert.That(shift.ElapsedShiftSeconds,Is.EqualTo(start).Within(.001f));
            Assert.That(Vector3.Distance(bear.localPosition,heldPosition),Is.LessThan(.0001f),"Humbie stays fixed in Marce's hug");
            Assert.That(Vector3.Distance(position,actor.transform.position),Is.GreaterThan(.2f));
            yield return CaptureUI("NSJ_Marce_Leaving_v2.png");
            bool openedNear=false;float finishDeadline=Time.realtimeSinceStartup+45;
            while(marce.BlocksSave&&Time.realtimeSinceStartup<finishDeadline)
            {
                if(!openedNear&&(bool)exitDoor.GetType().GetProperty("IsOpening",Private).GetValue(exitDoor))
                {
                    var threshold=(Vector3)exitDoor.GetType().GetProperty("TransitCenter",Private).GetValue(exitDoor);
                    Assert.That(Vector3.ProjectOnPlane(actor.transform.position-threshold,Vector3.up).magnitude,Is.LessThanOrEqualTo(1.6f));openedNear=true;
                }
                yield return null;
            }
            Assert.That(marce.BlocksSave,Is.False);Assert.That(openedNear,Is.True,"Marce opens the door after reaching its inside approach.");
            Assert.That(player.HasScriptedControls,Is.False);Assert.That(shift.IsCinematicPaused,Is.False);Assert.That(hotbar.GetComponent<CanvasGroup>().alpha,Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator AcceptanceIsCommittedOnlyAfterChoosingAndReplying()
        {
            var marce=PrepareInvitation();var inventory=InventorySystem.Instance;var run=PlayerDataManager.Instance.Data.run;int before=run.marceAcceptedVisits;
            marce.Interact(inventory.gameObject);yield return Choices();Assert.That(run.marceAcceptedVisits,Is.EqualTo(before));
            PlayerDialogueUI.Current.SelectChoice(0);
            float deadline=Time.realtimeSinceStartup+35;while(run.marceAcceptedVisits==before&&Time.realtimeSinceStartup<deadline)yield return null;
            Assert.That(run.marceAcceptedVisits,Is.EqualTo(before+1));
            deadline=Time.realtimeSinceStartup+30;
            while(marce.BlocksSave&&Time.realtimeSinceStartup<deadline)
            {Assert.That(marce.IsDeparting,Is.False);var actor=(GameObject)Get(marce,"_marce");if(actor)Assert.That(actor.GetComponent<MarceExitWalk>(),Is.Null);yield return null;}
            Assert.That(marce.BlocksSave,Is.False);Assert.That(Get(marce,"_marce"),Is.Null);
            Assert.That(run.marceDeclinedVisits,Is.Zero);Assert.That(inventory.GetComponent<PlayerController>().HasScriptedControls,Is.False);
        }
        [UnityTest] public IEnumerator SpeakerIsCenteredAboveDialogueAndHiddenForThoughtsAndChoices()
        {
            PrepareInvitation();
            var ui=PlayerDialogueUI.ShowConversation(("Marce: Chú có muốn chơi với cháu không?",false));
            var body=(TMPro.TextMeshProUGUI)Get(ui,"_text");var speaker=(TMPro.TextMeshProUGUI)Get(ui,"_speakerText");
            Assert.That(speaker.text,Is.EqualTo("Marce"));Assert.That(speaker.gameObject.activeSelf,Is.True);
            Assert.That(body.text,Is.EqualTo("Chú có muốn chơi với cháu không?"));
            Assert.That(speaker.rectTransform.anchorMin,Is.EqualTo(new Vector2(.5f,1)));
            Assert.That(speaker.rectTransform.anchoredPosition.y,Is.GreaterThan(0));
            yield return Seconds(1.8f);yield return CaptureUI("NSJ_Dialogue_Speaker_Header.png");
            PlayerDialogueUI.ShowConversation("Bảo vệ",("Đọc công việc cho kỹ nhé.",false));Assert.That(speaker.text,Is.EqualTo("Bảo vệ"));
            PlayerDialogueUI.ShowConversation(("Được, tôi hiểu rồi.",true));Assert.That(speaker.text,Is.EqualTo(NightShiftJanitor.Localization.GameLocalization.Pair("Bạn","You")));
            PlayerDialogueUI.ShowThought("Mình nên bắt đầu làm việc.");Assert.That(speaker.gameObject.activeSelf,Is.False);
            PlayerDialogueUI.ShowChoices(_=>{},"Đồng ý","Từ chối");Assert.That(speaker.gameObject.activeSelf,Is.False);
            ui.Clear();Assert.That(speaker.gameObject.activeSelf,Is.False);
        }
        [UnityTest] public IEnumerator ConversationLooksUpAtPlayerWithoutMovingBearAndRestoresOnDisable()
        {
            var marce=PrepareInvitation();yield return Seconds(.1f);
            var actor=(GameObject)Get(marce,"_marce");
            var nodes=actor.GetComponentsInChildren<Transform>(true);
            var head=nodes.Single(t=>t.name=="YMr Head");var neck=nodes.Single(t=>t.name=="YMr Neck");var bear=nodes.Single(t=>t.name=="Hmb");
            Quaternion restHead=head.localRotation,restNeck=neck.localRotation;Vector3 heldPosition=bear.localPosition;
            var camera=InventorySystem.Instance.GetComponent<PlayerLook>().PlayerCamera;
            Assert.That(camera.position.y,Is.GreaterThan(head.position.y));
            marce.Interact(InventorySystem.Instance.gameObject);yield return Choices();
            Assert.That(Quaternion.Angle(restHead,head.localRotation),Is.GreaterThan(2),"Marce tilts her head up during the conversation and choices.");
            Assert.That((float)Get(marce,"_conversationLookPitch"),Is.GreaterThan(0).And.LessThanOrEqualTo(45));
            Assert.That(Vector3.Distance(heldPosition,bear.localPosition),Is.LessThan(.0001f),"Head tracking leaves the teddy bear pose alone.");
            marce.enabled=false;
            Assert.That(Quaternion.Angle(restHead,head.localRotation),Is.LessThan(.1f));
            Assert.That(Quaternion.Angle(restNeck,neck.localRotation),Is.LessThan(.1f));
        }
        [UnityTest] public IEnumerator IgnoringCountsMissedAndDisplaysRedWarningWithoutLockingPlayer()
        {
            var marce=PrepareInvitation();var run=PlayerDataManager.Instance.Data.run;Set(marce,"_offerTimer",.03f);
            yield return Seconds(.2f);Assert.That(run.marceMissedVisits,Is.EqualTo(1));Assert.That(run.marceDeclinedVisits,Is.Zero);
            Assert.That(InventorySystem.Instance.GetComponent<PlayerController>().HasScriptedControls,Is.False);
            var warning=PlayerDialogueUI.Current.GetComponentsInChildren<TMPro.TMP_Text>(true).Single(t=>t.name=="NPC relationship warning");
            StringAssert.Contains("Marce",warning.text);Assert.That(warning.color.r,Is.GreaterThan(warning.color.g));
            yield return Seconds(2.7f);Assert.That(Get(marce,"_marce"),Is.Null);
        }
        [UnityTest] public IEnumerator CancellingConversationRestoresHudClockAndControl()
        {
            var marce=PrepareInvitation();marce.Interact(InventorySystem.Instance.gameObject);yield return Choices();
            marce.enabled=false;yield return null;
            Assert.That(PlayerDialogueUI.Current.IsChoosing,Is.False);Assert.That(InventorySystem.Instance.GetComponent<PlayerController>().HasScriptedControls,Is.False);
            Assert.That(Object.FindFirstObjectByType<ShiftTimeManager>().IsCinematicPaused,Is.False);Assert.That(Object.FindFirstObjectByType<HotbarUI>().GetComponent<CanvasGroup>().alpha,Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator FirstHumbiePickupCanBeReturnedWithoutChangingSlots()
        {
            var marce=PrepareInvitation();Call(marce,"RemoveMarce");
            PlayerDataManager.Instance.Data.run.marceIntroductionComplete=false;
            Set(marce,"_stage",System.Enum.ToObject(Get(marce,"_stage").GetType(),0));
            var inventory=InventorySystem.Instance;var player=inventory.GetComponent<PlayerController>();
            marce.Interact(player.gameObject);
            float deadline=Time.realtimeSinceStartup+15;
            while(marce.BlocksSave&&Time.realtimeSinceStartup<deadline)
            {if(PlayerDialogueUI.Current)PlayerDialogueUI.Current.Clear();yield return null;}
            Assert.That(marce.BlocksSave,Is.False,"Introduction finished");
            var humbie=(ItemDataSO)Get(marce,"humbie");
            Assert.That(inventory.ActiveItemData,Is.EqualTo(humbie),"Pickup leaves Humbie equipped");
            var actor=(GameObject)Get(marce,"_marce");Assert.That(actor,Is.Not.Null);
            yield return new WaitForSecondsRealtime(.3f);
            var lighting=Object.FindFirstObjectByType<RoomLightingRegions>();
            foreach(var surface in actor.GetComponentsInChildren<Renderer>())
                Assert.That(surface.renderingLayerMask&lighting.MaskAt(surface.bounds.center)&~1u,Is.Not.Zero,
                    $"Dynamically spawned Marce receives her room's lights: {surface.name}");
            var body=actor.GetComponent<BoxCollider>();Physics.SyncTransforms();
            var camera=player.GetComponentInChildren<Camera>();
            var ray=new Ray(camera.transform.position,(body.bounds.center-camera.transform.position).normalized);
            var interaction=player.GetComponent<PlayerInteraction>();
            var resolved=Call(interaction,"ResolveInteractable",ray);
            Assert.That(resolved,Is.SameAs(marce),$"Ray target={resolved}; distance={Vector3.Distance(ray.origin,body.bounds.center)}; prompt={marce.InteractionPrompt}");
            Assert.That(marce.InteractionPrompt,Does.Contain("Humbie"));
            marce.Interact(player.gameObject);
            Assert.That(inventory.ContainsItem(humbie),Is.False,"Return works immediately, without any slot change");
            marce.enabled=false;yield return null;
        }

        static MarceClassroomEncounter PrepareInvitation()
        {
            var marce=Object.FindFirstObjectByType<MarceClassroomEncounter>();var zone=(BoxCollider)Get(marce,"classroomZone");
            Vector3 spawn=default;bool found=false;
            for(float x=zone.bounds.min.x+2;x<zone.bounds.max.x-2&&!found;x+=2)
            for(float z=zone.bounds.min.z+2;z<zone.bounds.max.z-2&&!found;z+=2)
            {
                var p=new Vector3(x,zone.bounds.min.y,z);
                if(NavMesh.SamplePosition(p,out var hit,.5f,NavMesh.AllAreas)&&zone.bounds.Contains(hit.position+Vector3.up*.2f)&&
                    (bool)Call(marce,"IsStandingSpaceClear",hit.position)){spawn=hit.position;found=true;}
            }
            Assert.That(found,Is.True,"A navmesh standing point is needed in North_B");
            var inventory=InventorySystem.Instance;var controller=inventory.GetComponent<CharacterController>();controller.enabled=false;
            inventory.transform.position=spawn+Vector3.right*2+Vector3.up*(controller.height*.5f-controller.center.y+.04f);controller.enabled=true;
            inventory.transform.rotation=Quaternion.LookRotation(-Vector3.right);inventory.GetComponent<PlayerMovement>().RestoreVelocity(Vector3.zero);
            marce.Restore(new MarceGameSaveData{classroomStage=4,classroomMarcePosition=spawn,classroomSpawnReady=true,classroomOfferTimer=60});
            Call(marce,"SpawnMarce",(GameObject)Get(marce,"normalMarce"),true,false);return marce;
        }
        static IEnumerator Choices()
        {float deadline=Time.realtimeSinceStartup+30;while((!PlayerDialogueUI.Current||!PlayerDialogueUI.Current.IsChoosing)&&Time.realtimeSinceStartup<deadline)yield return null;Assert.That(PlayerDialogueUI.Current&&PlayerDialogueUI.Current.IsChoosing,Is.True);}
        static IEnumerator Departure(MarceClassroomEncounter marce)
        {float deadline=Time.realtimeSinceStartup+30;while(!marce.IsDeparting&&Time.realtimeSinceStartup<deadline)yield return null;Assert.That(marce.IsDeparting,Is.True);}
        static IEnumerator Finished(MarceClassroomEncounter marce)
        {float deadline=Time.realtimeSinceStartup+45;while(marce.BlocksSave&&Time.realtimeSinceStartup<deadline)yield return null;Assert.That(marce.BlocksSave,Is.False,"Conversation/departure must finish");}
        static IEnumerator CaptureUI(string file)
        {
            yield return null;yield return null;
            string path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),file);
            ScreenCapture.CaptureScreenshot(path);yield return null;yield return null;
            Debug.Log("MARCE_CAPTURE "+path);
        }
        static IEnumerator Seconds(float seconds){float until=Time.time+seconds;while(Time.time<until)yield return null;}
    }
}
