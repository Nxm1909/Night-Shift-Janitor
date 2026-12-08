using System.Collections;
using System.Linq;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class MarceTheftSceneTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Vector3 CartStart = new(-604.84f, 4.445f, -210f);

        [UnityTearDown]
        public IEnumerator LeavePlayMode()
        {
            Time.captureFramerate = 0;
            if (Application.isPlaying) yield return new ExitPlayMode();
            UnityEditor.SessionState.SetBool("NSJ.CampusArrivalTests",false);
        }

        [UnityTest]
        public IEnumerator FindingHumbieInNorthBStartsTheFirstMeeting()
        {
            var marce = Object.FindAnyObjectByType<MarceClassroomEncounter>();
            var smilly = Object.FindAnyObjectByType<SmillyFirstEntryEncounter>();
            var inventory = InventorySystem.Instance;
            var run = PlayerDataManager.Instance.Data.run;
            run.marceIntroductionComplete = false;
            run.smillyClassroomIntroductionSeen = false;
            smilly.ResetEncounter();
            marce.ResetEncounter();
            yield return null;

            var bear = (GameObject)Get(marce, "deskBear");
            Assert.That(bear.activeInHierarchy, Is.True);
            Assert.That(marce.transform.parent.name, Is.EqualTo("Marce"));
            var zone = (BoxCollider)Get(marce, "classroomZone");
            Assert.That(zone.bounds.Contains(bear.transform.position), Is.True);
            var desk = GameObject.Find("T10_Source_North_B_Desk__4__18").GetComponent<Renderer>().bounds;
            var bearBounds = bear.GetComponent<Renderer>().bounds;
            Assert.That(bearBounds.center.x, Is.InRange(desk.min.x, desk.max.x));
            Assert.That(bearBounds.center.z, Is.InRange(desk.min.z, desk.max.z));
            Assert.That(bearBounds.min.y, Is.EqualTo(desk.max.y).Within(0.02f));
            Vector3 feet = bear.transform.position + Vector3.left * 1.8f;
            feet.y = zone.bounds.min.y;
            PlacePlayer(inventory, feet);
            inventory.transform.rotation = Quaternion.LookRotation(Vector3.right);

            marce.Interact(inventory.gameObject);
            Assert.That(inventory.ContainsItem((ItemDataSO)Get(marce, "humbie")), Is.True);
            Assert.That(bear.activeSelf, Is.False);
            Assert.That(smilly.TryEnterClassroom(), Is.False, "Humbie has already started Marce's meeting.");
            float meetingDeadline = Time.time + 35f;
            float realDeadline = Time.realtimeSinceStartup + 30f;
            while (Get(marce, "_conversation") != null && Time.time < meetingDeadline &&
                   Time.realtimeSinceStartup < realDeadline) yield return null;
            Assert.That((GameObject)Get(marce, "_marce"), Is.Not.Null);
            Assert.That(((GameObject)Get(marce,"_marce")).GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Hmb").gameObject.activeSelf,Is.False,"Marce has not received Humbie yet.");
            Assert.That(Get(marce, "_conversation"), Is.Null);
            Assert.That(smilly.IsLightScareActive, Is.False);

            typeof(SmillyFirstEntryEncounter).GetField("_hasEntered", Private).SetValue(smilly, true);
            typeof(SmillyFirstEntryEncounter).GetField("_untilNextScare", Private).SetValue(smilly, 0f);
            ((LightSwitchInteract)Get(smilly, "classroomSwitch")).SetLights(true);
            int accepted = run.marceAcceptedVisits;
            marce.Interact(inventory.gameObject);
            Assert.That(inventory.ContainsItem((ItemDataSO)Get(marce, "humbie")), Is.False);
            yield return WaitForDialogueEnd(marce);
            yield return WaitForGameSeconds(1f);
            Assert.That(run.marceAcceptedVisits, Is.EqualTo(accepted));
            Assert.That(smilly.IsLightScareActive, Is.False, "Smilly waits through the invitation and the two-second delay.");
            yield return WaitForGameSeconds(1.2f);
            Assert.That(run.marceAcceptedVisits, Is.EqualTo(accepted), "The first invitation waits for an explicit choice.");
            yield return ChoosePlay(marce);
            Assert.That(run.marceAcceptedVisits, Is.EqualTo(accepted + 1));
            Assert.That(smilly.IsLightScareActive, Is.False);
        }

        [UnityTest]
        public IEnumerator ThirdVisitStealsAWorldToolAndPlayingResetsRefusals()
        {
            var marce = Object.FindAnyObjectByType<MarceClassroomEncounter>();
            var inventory = InventorySystem.Instance;
            var cart = (PushableCart)Get(marce, "theftCart");
            var run = PlayerDataManager.Instance.Data.run;
            PlacePlayer(inventory, CartStart + Vector3.forward * 3f);
            PlaceCart(cart, CartStart);

            Invoke(marce, "RefuseVisit");
            Assert.That(run.marceRageUnlocked, Is.False);
            Invoke(marce, "RefuseVisit");
            Assert.That(run.marceRageUnlocked, Is.True);
            Assert.That(run.marceDeclinedVisits, Is.EqualTo(2));
            cart.Interact(inventory.gameObject);
            Assert.That(cart.IsPushing, Is.True);
            Invoke(marce, "ScheduleNextVisit", 0f);
            yield return null;
            Assert.That(marce.IsTheftBlackoutActive, Is.False);
            cart.Release();
            PlaceCart(cart, CartStart);
            inventory.transform.rotation = Quaternion.identity;
            Invoke(marce, "ScheduleNextVisit", 0f);
            yield return null;

            Assert.That(marce.IsTheftBlackoutActive, Is.True);
            var stolen = marce.CaptureSaveData("test");
            Assert.That(stolen.stolenItemId, Is.EqualTo("Mop").Or.EqualTo("broom"));
            Assert.That(Vector3.Distance(cart.transform.position, CartStart), Is.LessThan(0.01f));
            var floor = (Transform)Get(marce, "theftFloor");
            Assert.That(floor.GetComponentsInChildren<Light>().Any(light => light.enabled), Is.False);
            yield return WaitForGameSeconds(2.8f);
            Assert.That(marce.IsTheftBlackoutActive, Is.True);
            yield return WaitForGameSeconds(0.4f);
            Assert.That(marce.IsTheftBlackoutActive, Is.False);
            Assert.That(floor.GetComponentsInChildren<Light>().Any(light => light.enabled), Is.True);
            yield return WaitForDialogueEnd(marce);

            var clue = (GameObject)Get(marce, "_theftClue");
            Bounds bin = cart.GetComponentInChildren<TrashBinInteractable>().GetComponent<Collider>().bounds;
            Assert.That(clue.transform.position.y, Is.LessThan(bin.center.y));
            Assert.That(Physics.Raycast(clue.transform.position + Vector3.up * 0.1f, Vector3.down, out var deck, 0.3f), Is.True);
            Assert.That(deck.transform.IsChildOf(cart.transform), Is.True);
            PlacePlayer(inventory, new Vector3(clue.transform.position.x - 1.5f, CartStart.y, clue.transform.position.z));
            Assert.That(marce.InteractionPrompt, Is.Not.Empty);
            marce.Interact(inventory.gameObject);
            Assert.That(marce.CaptureSaveData("test").theftClueFound, Is.True);
            Assert.That(MarceClassroomEncounter.CanRestore(marce.CaptureSaveData("test")), Is.True);
            yield return WaitForDialogueEnd(marce);

            var room = Get(marce, "CurrentTheftRoom");
            var door = ((ClassroomHidingDoor[])GetPublic(room, "doors"))[0];
            door.Interact(inventory.gameObject);
            yield return WaitForGameSeconds(0.8f);
            Assert.That(DoorIsOpen(door), Is.True);

            Vector3 hidingSpot = (Vector3)GetPublic(room, "marcePosition");
            PlacePlayer(inventory, hidingSpot);
            yield return null;
            Assert.That(marce.CaptureSaveData("test").theftQuestionAsked, Is.True);
            yield return WaitForDialogueEnd(marce);
            Assert.That(marce.InteractionPrompt, Is.Not.Empty);
            marce.Interact(inventory.gameObject);
            yield return ChoosePlay(marce);
            Assert.That(run.marceDeclinedVisits, Is.Zero);
            Assert.That(run.marceReconciliations, Is.EqualTo(1));
            yield return WaitForGameSeconds(2.2f);
            var feedback = (PlayerDialogueUI)Get(marce, "_dialogue");
            Assert.That(feedback.IsPlaying, Is.True);
            Assert.That(feedback.GetComponentInChildren<TMPro.TextMeshProUGUI>().fontSize, Is.EqualTo(52f));
            yield return WaitForDialogueEnd(marce);
            Assert.That(feedback.IsPlaying, Is.False);
            float releaseDeadline = Time.realtimeSinceStartup + 35f;
            while (Get(marce, "_conversation") != null && Time.realtimeSinceStartup < releaseDeadline)
                yield return null;
            Assert.That(Get(marce, "_conversation"), Is.Null);

            var pickup = Object.FindObjectsByType<WorldItemPickup>(FindObjectsSortMode.None)
                .Single(p => p.RuntimeSaveId == stolen.stolenRuntimeId);
            var stolenItem = pickup.ItemData;
            pickup.Interact(inventory.gameObject);
            float pickedBy = Time.realtimeSinceStartup + 4f;   // a pick-up from the floor waits for its animation
            while (!inventory.ContainsItem(stolenItem) && Time.realtimeSinceStartup < pickedBy) yield return null;
            Assert.That(inventory.ContainsItem(stolenItem), Is.True);
            Vector3 threshold = (Vector3)door.GetType().GetProperty("ThresholdCenter", Private).GetValue(door);
            threshold.y = hidingSpot.y;
            PlacePlayer(inventory, threshold - door.Inward);
            yield return null;
            Assert.That(marce.CaptureSaveData("test").stolenItemId, Is.Null);
            Assert.That(DoorIsOpen(door), Is.True, "The player still occupies the sweep of the door.");

            PlacePlayer(inventory, threshold - door.Inward * 6f);
            yield return WaitForGameSeconds(1f);
            Assert.That(DoorIsOpen(door), Is.False);
        }

        [UnityTest]
        public IEnumerator WhenBothToolsAreHeldMarceMovesTheOriginalCartAndItsBin()
        {
            var marce = Object.FindAnyObjectByType<MarceClassroomEncounter>();
            var inventory = InventorySystem.Instance;
            var cart = (PushableCart)Get(marce, "theftCart");
            var run = PlayerDataManager.Instance.Data.run;
            PlacePlayer(inventory, CartStart + Vector3.forward * 3f);
            PlaceCart(cart, CartStart);

            foreach (var slot in cart.GetComponentsInChildren<CartToolSlot>())
            {
                var pickup = slot.GetComponentInChildren<WorldItemPickup>();
                pickup.Interact(inventory.gameObject);
                Assert.That(inventory.ContainsItem(slot.Item), Is.True);
            }
            var bin = cart.GetComponentInChildren<TrashBinInteractable>();
            inventory.transform.rotation = Quaternion.identity;
            run.marceDeclinedVisits = 2;
            run.marceRageUnlocked = true;
            Invoke(marce, "ScheduleNextVisit", 0f);
            yield return null;

            var stolen = marce.CaptureSaveData("test");
            Assert.That(stolen.stolenItemId, Is.EqualTo("cart"));
            Assert.That(cart.GetComponentInChildren<TrashBinInteractable>(), Is.SameAs(bin));
            Assert.That(Vector3.Distance(cart.transform.position, CartStart), Is.GreaterThan(5f));
            Assert.That(Vector3.Distance(stolen.theftCluePosition, CartStart), Is.LessThan(0.2f));
            yield return WaitForGameSeconds(3.2f);
            Assert.That(marce.IsTheftBlackoutActive, Is.False);

            var room = Get(marce, "CurrentTheftRoom");
            var door = ((ClassroomHidingDoor[])GetPublic(room, "doors"))[0];
            Vector3 threshold = (Vector3)door.GetType().GetProperty("ThresholdCenter", Private).GetValue(door);
            threshold.y = CartStart.y;
            PlacePlayer(inventory, cart.transform.position);
            cart.Interact(inventory.gameObject);
            Assert.That(cart.IsPushedBy(inventory.transform), Is.True);
            Vector3 outside = threshold - door.Inward * 6f;
            PlaceCart(cart, outside);
            PlacePlayer(inventory, outside);
            yield return WaitForGameSeconds(0.15f);
            Assert.That(marce.CaptureSaveData("test").stolenItemId, Is.Null);
            Assert.That(Get(Get(marce, "_dialogue"), "_currentLine"),
                Is.EqualTo(GameLocalization.Pair("Marce: Chắc là không rồi.", "Marce: I guess not.")));
            Assert.That(run.marceDeclinedVisits, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator RefusingDuringTheftLeavesTheBearClueAndDoesNotRespawnMarce()
        {
            var marce=Object.FindAnyObjectByType<MarceClassroomEncounter>();
            yield return PrepareTheftInvitation(marce);
            marce.Interact(InventorySystem.Instance.gameObject);
            yield return WaitForChoices();PlayerDialogueUI.Current.SelectChoice(1);
            float deadline=Time.realtimeSinceStartup+50;
            while(marce.BlocksSave&&Time.realtimeSinceStartup<deadline)yield return null;
            Assert.That(marce.BlocksSave,Is.False);
            Assert.That(PlayerDataManager.Instance.Data.run.marceDeclinedVisits,Is.EqualTo(1));
            yield return WaitForGameSeconds(.2f);
            Assert.That(Get(marce,"_marce"),Is.Null);
            Assert.That((GameObject)Get(marce,"_theftClue"),Is.Not.Null);
            Assert.That(marce.CaptureSaveData("test").stolenItemId,Is.Not.Null.And.Not.Empty);
            Assert.That(InventorySystem.Instance.GetComponent<PlayerController>().HasScriptedControls,Is.False);
        }

        [UnityTest]
        public IEnumerator IgnoringDuringTheftWarnsAndLeavesEquipmentAndBearClue()
        {
            var marce=Object.FindAnyObjectByType<MarceClassroomEncounter>();yield return PrepareTheftInvitation(marce);
            marce.GetType().GetField("_theftIgnoreRemaining",Private).SetValue(marce,.03f);
            yield return WaitForGameSeconds(.9f);
            Assert.That(PlayerDataManager.Instance.Data.run.marceMissedVisits,Is.EqualTo(1));
            Assert.That(Get(marce,"_marce"),Is.Null);Assert.That((GameObject)Get(marce,"_theftClue"),Is.Not.Null);
            Assert.That(marce.CaptureSaveData("test").stolenItemId,Is.Not.Null.And.Not.Empty);
            Assert.That(InventorySystem.Instance.GetComponent<PlayerController>().HasScriptedControls,Is.False);
            Assert.That(PlayerDialogueUI.Current.GetComponentsInChildren<TMPro.TMP_Text>(true).Any(t=>t.name=="NPC relationship warning"&&t.text.Contains("Marce")),Is.True);
        }

        private static IEnumerator PrepareTheftInvitation(MarceClassroomEncounter marce)
        {
            Assert.That((bool)marce.GetType().GetMethod("StartTheftInRoom",Private).Invoke(marce,new object[]{0,null}),Is.True);
            yield return WaitForGameSeconds(3.2f);yield return WaitForDialogueEnd(marce);
            var room=Get(marce,"CurrentTheftRoom");PlacePlayer(InventorySystem.Instance,(Vector3)GetPublic(room,"marcePosition"));yield return null;
            var actor=(GameObject)Get(marce,"_marce");Assert.That(actor,Is.Not.Null);
            Assert.That(actor.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Hmb").gameObject.activeSelf,Is.False,"Humbie is left as the clue, not duplicated in her arms.");
            Assert.That(marce.InteractionPrompt,Is.Not.Empty);
        }
        private static IEnumerator WaitForChoices()
        {
            float until=Time.realtimeSinceStartup+30;
            while((!PlayerDialogueUI.Current||!PlayerDialogueUI.Current.IsChoosing)&&Time.realtimeSinceStartup<until)yield return null;
            Assert.That(PlayerDialogueUI.Current&&PlayerDialogueUI.Current.IsChoosing,Is.True);
        }

        [UnitySetUp]
        public IEnumerator PrepareShift()
        {
            UnityEditor.SessionState.SetBool("NSJ.CampusArrivalTests",true);
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            yield return new EnterPlayMode();
            Assert.That(Application.isPlaying, Is.True);
            var localization = GameLocalization.InitializeAsync();
            float deadline = Time.realtimeSinceStartup + 15f;
            while (!localization.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(localization.IsCompletedSuccessfully, Is.True);
            Time.timeScale = 1f;
            Time.captureFramerate = 30;
            var bootstrapper = Object.FindAnyObjectByType<DayBootstrapper>();
            PlayerDataManager.Instance.Data.run.campusArrivalSeen=true;
            Invoke(bootstrapper, "EnterGameplay", false);
            var shift = Object.FindAnyObjectByType<ShiftTimeManager>();
            shift.GetType().GetField("_phase", Private).SetValue(shift, ShiftPhase.PREPARING);
            shift.TryStartShift();
            Object.FindAnyObjectByType<AbnormalEventDirector>()?.SetGameplayPaused(true);
            var run = PlayerDataManager.Instance.Data.run;
            run.marceIntroductionComplete = true;
            run.marceRageUnlocked = false;
            run.marceTheftTriggered = false;
            run.marceDeclinedVisits = 0;
            run.marceRefusalsThatDay = 0;
            run.marceReconciliations = 0;
            run.marceSpawnsThatDay = 0;
        }

        private static IEnumerator WaitForGameSeconds(float seconds)
        {
            float deadline = Time.time + seconds;
            float timeout = Time.realtimeSinceStartup + 20f;
            while (Time.time < deadline && Time.realtimeSinceStartup < timeout) yield return null;
            Assert.That(Time.time, Is.GreaterThanOrEqualTo(deadline));
        }
        private static IEnumerator ChoosePlay(MarceClassroomEncounter marce)
        {
            float until=Time.realtimeSinceStartup+30;
            while((!PlayerDialogueUI.Current||!PlayerDialogueUI.Current.IsChoosing)&&Time.realtimeSinceStartup<until)yield return null;
            Assert.That(PlayerDialogueUI.Current&&PlayerDialogueUI.Current.IsChoosing,Is.True);
            int before=PlayerDataManager.Instance.Data.run.marceAcceptedVisits;PlayerDialogueUI.Current.SelectChoice(0);
            until=Time.realtimeSinceStartup+30;
            while(PlayerDataManager.Instance.Data.run.marceAcceptedVisits==before&&Time.realtimeSinceStartup<until)yield return null;
            Assert.That(PlayerDataManager.Instance.Data.run.marceAcceptedVisits,Is.EqualTo(before+1));
        }

        private static IEnumerator WaitForDialogueEnd(MarceClassroomEncounter marce)
        {
            var dialogue = (PlayerDialogueUI)Get(marce, "_dialogue");
            float timeout = Time.realtimeSinceStartup + 25f;
            while (dialogue != null && dialogue.IsPlaying && Time.realtimeSinceStartup < timeout) yield return null;
            Assert.That(dialogue == null || !dialogue.IsPlaying, Is.True, "Marce's dialogue should finish.");
        }

        private static bool DoorIsOpen(ClassroomHidingDoor door) =>
            (bool)door.GetType().GetProperty("IsOpen", Private).GetValue(door);

        private static object Get(object instance, string member) =>
            instance.GetType().GetField(member, Private)?.GetValue(instance) ??
            instance.GetType().GetProperty(member, Private)?.GetValue(instance);

        private static object GetPublic(object instance, string member) =>
            instance.GetType().GetField(member).GetValue(instance);

        private static void Invoke(object instance, string method, params object[] arguments) =>
            instance.GetType().GetMethod(method, Private).Invoke(instance, arguments);

        private static void PlacePlayer(InventorySystem inventory, Vector3 floor)
        {
            var controller = inventory.GetComponent<CharacterController>();
            controller.enabled = false;
            inventory.transform.position = floor + Vector3.up * (controller.height * 0.5f - controller.center.y + 0.04f);
            controller.enabled = true;
            inventory.GetComponent<PlayerMovement>().RestoreVelocity(Vector3.zero);
            Physics.SyncTransforms();
        }

        private static void PlaceCart(PushableCart cart, Vector3 position)
        {
            var body = cart.GetComponent<Rigidbody>();
            body.position = position;
            cart.transform.position = position;
            Physics.SyncTransforms();
        }
    }
}
