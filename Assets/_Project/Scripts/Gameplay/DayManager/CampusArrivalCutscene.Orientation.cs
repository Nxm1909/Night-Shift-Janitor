using System.Collections;
using System.Linq;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.Save;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    public sealed partial class CampusArrivalCutscene
    {
        [Header("First-day orientation")]
        [SerializeField] private PushableCart cart;
        [SerializeField] private ItemDataSO flashlight;
        [SerializeField] private WorldItemPickup looseFlashlight;
        [SerializeField] private ElevatorTeleporter[] groundElevators;
        [SerializeField] private Vector3[] elevatorPath, evictionPath;
        private ShiftTimeManager shift;
        private bool subscribed;
        private int _identityChoice;
        private float nextEscortAttempt, nextCartReminder;
        private GameObject handoffVisual;
        private readonly System.Collections.Generic.List<Vector3> escortTrail=new();
        private int escortTrailCursor;
        private float originalPlayerStep,originalGuardStep;
        private bool changedStepOffsets;
        [Header("Hallway Thought")]
        [SerializeField, Min(1f)] private float hallwayThoughtDistance = 4f;
        private bool workFloorLookPending;
        [Header("Later-day guard")]
        [SerializeField] private Transform securityPost;
        [SerializeField, Min(.5f)] private float securityStandDistance = 1.2f;
        private int guardPostedDay;
        private ElevatorTeleporter arrivedWorkElevator;
        private static RunSaveData Run => PlayerDataManager.Instance?.Data?.run;
        private static string GuardName => GameLocalization.Pair("Bảo vệ", "Guard");
        public int OrientationStep => Run?.guardOrientationStep ?? 0;
        public Vector3[] ElevatorPath => elevatorPath;
        public Vector3[] EvictionPath => evictionPath;
        private bool EscortingCart => Stage=="ElevatorEscort" && cart && cart.IsPushedBy(player.transform);

        private void InitializeOrientation()
        {
            look=player.GetComponent<PlayerLook>();movement=player.GetComponent<PlayerMovement>();
            capsule=player.GetComponent<CharacterController>();guardCapsule=guard.GetComponent<CharacterController>();
            shift=FindFirstObjectByType<ShiftTimeManager>();
            if(!subscribed)
            {
                if(shift)shift.ShiftStarted+=WorkFloorExited;
                if(groundElevators!=null)foreach(var lift in groundElevators)if(lift)lift.Travelled+=LeftCampus;
                subscribed=true;
            }
            if(Run?.currentDay>1)UpdateLaterDayGuard();
        }
        private void UnsubscribeOrientation()
        {
            if(shift)shift.ShiftStarted-=WorkFloorExited;
            if(groundElevators!=null)foreach(var lift in groundElevators)if(lift)lift.Travelled-=LeftCampus;
            subscribed=false;
            if(handoffVisual)Destroy(handoffVisual);
        }
        private void RestoreOrientation()
        {
            if(IsPlaying)return;
            if(OrientationStep>=4){guard.gameObject.SetActive(false);Stage="Complete";return;}
            guard.gameObject.SetActive(true);
            if(OrientationStep<=2){PlaceGuard(notebookStandPoint,Quaternion.identity,true);FacePlayer();}
            else if(elevatorPath!=null&&elevatorPath.Length>0)PlaceGuard(elevatorPath[elevatorPath.Length-1],Quaternion.identity,true);
            Stage=OrientationStep==1?"AwaitNotebook":OrientationStep==2?"AwaitCart":"AwaitElevator";
        }
        private void Update()
        {
            UpdateSkipInput();
            if(Run?.currentDay>1)UpdateLaterDayGuard();
            if(workFloorLookPending&&!IsPlaying&&CanLookAroundWorkFloor())
            {workFloorLookPending=false;PlayWorkFloorThought();return;}
            if(IsPlaying||Run?.currentDay!=1||OrientationStep!=2||!cart||!cart.IsPushedBy(player.transform)||Time.time<nextEscortAttempt)return;
            var game=FindFirstObjectByType<DayBootstrapper>();
            if(game&&!game.IsGameplayActive)return;
            nextEscortAttempt=Time.time+5;
            StartOrientationSequence(EscortToElevator());
        }
        private void StartOrientationSequence(IEnumerator routine)
        {
            InitializeOrientation();LockArrivalControls();
            dialogueHud??=PlayerDialogueUI.BeginInteraction();sequence=StartCoroutine(routine);
        }
        private void FinishInteractiveStage(string stage)
        {Stage=stage;Release();sequence=null;}
        private IEnumerator GuardSays(params (string Vietnamese,string English)[] lines)
        {
            dialogue=PlayerDialogueUI.ShowConversation(GuardName,lines.Select(line=>(GameLocalization.Pair(line.Vietnamese,line.English),false)).ToArray());
            while(dialogue&&dialogue.IsPlaying)yield return null;
        }
        private IEnumerator PlayerSays(string vi,string en)
        {
            dialogue=PlayerDialogueUI.ShowConversation((GameLocalization.Pair(vi,en),true));
            while(dialogue&&dialogue.IsPlaying)yield return null;
        }
        private IEnumerator ChooseIdentity()
        {
            Stage="ChooseIdentity";int choice=-2;
            dialogue=PlayerDialogueUI.ShowChoices(i=>choice=i,
                GameLocalization.Pair("Trả lời đàng hoàng","Answer politely"),
                GameLocalization.Pair("Im lặng","Stay silent"));
            while(choice==-2)yield return null;
            if(choice<0){Abort();yield break;}
            if(choice==1)
            {
                yield return PlayerSays("…","…");
                yield return GuardSays(("Ơ? Thằng này, hỏi không chịu trả lời. Bộ tính làm gì khả nghi à?","Hey, I'm asking you a question. Are you up to something?"),
                    ("Anh kia, còn không trả lời thì xin mời anh ra khỏi trường.","Answer me, or I'm going to have to ask you to leave."));
                Stage="ChooseAfterSilence";choice=-2;
                dialogue=PlayerDialogueUI.ShowChoices(i=>choice=i,GameLocalization.Pair("Trả lời","Answer him"),GameLocalization.Pair("Tiếp tục im lặng","Keep quiet"));
                while(choice==-2)yield return null;
                if(choice<0){Abort();yield break;}
                if(choice==1){_identityChoice=2;yield return PlayerSays("…","…");yield return GuardSays(("Mời anh ra khỏi trường.","You need to leave. Now."));yield break;}
            }
            _identityChoice=0;
            yield return PlayerSays("Dạ, em xin được việc vào đây làm lao công trực đêm ạ.","I've just been hired as the night janitor, sir.");
        }
        private IEnumerator EjectFromCampus()
        {
            Stage="Evicted";
            if(evictionPath==null||evictionPath.Length<2){Debug.LogError("Guard eviction route is missing.",this);Abort();yield break;}
            guard.SetGesture(GuardPresentation.Gesture.ShoulderTap,player.transform.position+Vector3.up*1.4f);
            foreach(var point in evictionPath){yield return WalkPlayer(point);if(!IsPlaying)yield break;}
            yield return new WaitForSeconds(.4f);
            FindFirstObjectByType<StressEffectsController>()?.PlayCampusDismissal();
            Release();sequence=null;Stage="GameOver";
        }
        public string GuardInteractionPrompt => !IsPlaying&&guard&&guard.gameObject.activeSelf&&
            (Run?.currentDay>1||Run?.currentDay==1&&(OrientationStep==1||(OrientationStep==3&&!Run.guardFlashlightGiven)))
            ?GameLocalization.Pair("[E] Nói chuyện với bảo vệ","[E] Talk to the guard"):string.Empty;
        public void InteractWithGuard(GameObject interactor)
        {
            if(!interactor||interactor!=player.gameObject||string.IsNullOrEmpty(GuardInteractionPrompt))return;
            StartOrientationSequence(Run?.currentDay>1?LaterDayGreeting():OrientationStep==3?FinishHandoff():AfterNotebook());
        }
        private void UpdateLaterDayGuard()
        {
            if(!guard||!player||entrancePath==null||entrancePath.Length==0)return;
            if(!capsule)capsule=player.GetComponent<CharacterController>();
            if(!guardCapsule)guardCapsule=guard.GetComponent<CharacterController>();
            bool onCampus=Vector3.ProjectOnPlane(player.transform.position-entrancePath[0],Vector3.up).sqrMagnitude<120f*120f;
            if(!onCampus){guard.gameObject.SetActive(false);guardPostedDay=0;return;}
            if(guardPostedDay==Run.currentDay&&guard.gameObject.activeSelf)return;
            Vector3 entry=entrancePath[entrancePath.Length-1];
            Vector3 point=notebookStandPoint;
            if(securityPost)
            {
                var renderers=securityPost.GetComponentsInChildren<Renderer>(true);
                if(renderers.Length>0)
                {
                    Bounds bounds=renderers[0].bounds;foreach(var renderer in renderers)bounds.Encapsulate(renderer.bounds);
                    Vector3 outward=Vector3.ProjectOnPlane(entry-bounds.center,Vector3.up).normalized;
                    if(outward.sqrMagnitude<.01f)outward=Vector3.forward;
                    point=bounds.ClosestPoint(new Vector3(entry.x,bounds.center.y,entry.z))+outward*securityStandDistance;
                }
                else point=securityPost.position+securityPost.forward*securityStandDistance;
            }
            point.y=entrancePath[0].y;
            Vector3 facing=Vector3.ProjectOnPlane(entrancePath[0]-point,Vector3.up);
            guard.gameObject.SetActive(true);
            PlaceGuard(point,facing.sqrMagnitude>.01f?Quaternion.LookRotation(facing):Quaternion.identity,true);
            guard.SetWalking(0);guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            guardPostedDay=Run.currentDay;
        }
        private IEnumerator LaterDayGreeting()
        {
            Stage="LaterDayGreeting";FacePlayer();
            yield return GuardSays(("Ồ, tới rồi à", "Oh, you're here."),
                ("Hôm nay cũng làm việc chăm chỉ nhá", "Work hard today, too."));
            FinishInteractiveStage("LaterDayReady");
        }
        private IEnumerator AfterNotebook()
        {
            Stage="GuardAfterNotebook";
            FacePlayer();
            if(FindFirstObjectByType<MissionSystem>()?.IsAccepted!=true)
            {
                yield return GuardSays(("Cậu đọc cuốn sổ và nhận ca trước nhé. Xong thì quay lại đây.","Read the logbook and sign in first, then come back to me."));
                FinishInteractiveStage("AwaitNotebook");yield break;
            }
            yield return Focus(guard.FacePosition,.45f);
            yield return GuardSays(("Xong rồi à? Giờ cậu thấy cái xe đẩy đằng kia không? Đẩy nó rồi đi theo tôi.","All set? See that cart over there? Grab it and follow me."));
            if(cart){cart.PrioritizePushing=true;yield return Focus(cart.BodyCenter,.6f);}
            Run.guardOrientationStep=2;FinishInteractiveStage("AwaitCart");
        }
        private IEnumerator EscortToElevator()
        {
            Stage="ElevatorEscort";
            player.SetScriptedControlPermissions(this,allowLook:true);look.SetScriptedFreeLook(true);
            if(elevatorPath==null||elevatorPath.Length<2){Debug.LogError("Guard elevator route is missing.",this);Abort();yield break;}
            cart.FollowPlayerBodyHeading=true;
            originalPlayerStep=capsule.stepOffset;originalGuardStep=guardCapsule.stepOffset;changedStepOffsets=true;
            capsule.stepOffset=Mathf.Max(capsule.stepOffset,.4f);guardCapsule.stepOffset=Mathf.Max(guardCapsule.stepOffset,.4f);
            escortTrail.Clear();escortTrailCursor=1;
            for(int i=0;i<elevatorPath.Length;i++)
            {
                yield return EscortTo(elevatorPath[i],i>0);if(!IsPlaying)yield break;
                if(!cart.IsPushedBy(player.transform)){FinishInteractiveStage("AwaitCart");yield break;}
            }
            Stage="ElevatorBriefing";look.SetScriptedFreeLook(false);player.SetScriptedControlPermissions(this,allowLook:false);guard.SetWalking(0);cart.Release();cart.FollowPlayerBodyHeading=false;
            // Walk around the parked cart before the handover; never move through it.
            Vector3 front=Vector3.ProjectOnPlane(guard.transform.position-player.transform.position,Vector3.up).normalized;
            Vector3 side=Vector3.Cross(Vector3.up,front);
            var floor=player.transform.position;floor.y=guard.transform.position.y;
            foreach(var point in new[]{guard.transform.position+side*2.4f,floor+side*2.4f+front*.8f,floor+side*1.3f+front*.8f})
            {yield return EscortTo(point,false);if(!IsPlaying)yield break;}
            guard.SetWalking(0);
            FacePlayer();
            yield return ElevatorBriefing();
        }
        private IEnumerator ElevatorBriefing()
        {
            Stage="ElevatorBriefing";
            yield return Focus(guard.FacePosition,.65f);
            yield return GuardSays(("Giờ cậu lên tầng dọn dẹp xong thì nhớ kiểm tra và tắt hết đèn đi.","Once you've cleaned the floor, check every room and turn all the lights off."),
                ("Xong việc thì đẩy xe về lại chỗ cuốn sổ để trả ca là xong.","When you're done, bring the cart back to the logbook and sign out."),
                ("À, suýt thì quên mất. Đây, đèn pin này.","Oh, nearly forgot. Here's a flashlight."));
            Run.guardOrientationStep=3;yield return GiveFlashlight();
            Completed=true;
            FinishInteractiveStage("AwaitElevator");
        }
        private IEnumerator FinishHandoff(){yield return GiveFlashlight();FinishInteractiveStage("AwaitElevator");}
        private IEnumerator GiveFlashlight()
        {
            var inventory=player.GetComponent<InventorySystem>();
            if(!flashlight){Debug.LogError("Guard flashlight item is missing.",this);yield break;}
            if(!inventory.ContainsItem(flashlight))
            {
                if(flashlight.WorldPrefab&&guard.Hand)
                {
                    handoffVisual=Instantiate(flashlight.WorldPrefab,guard.Hand);
                    foreach(var collider in handoffVisual.GetComponentsInChildren<Collider>())collider.enabled=false;
                    foreach(var behaviour in handoffVisual.GetComponentsInChildren<MonoBehaviour>())behaviour.enabled=false;
                    foreach(var body in handoffVisual.GetComponentsInChildren<Rigidbody>()){body.isKinematic=true;body.useGravity=false;}
                    foreach(var lamp in handoffVisual.GetComponentsInChildren<Light>())lamp.enabled=false;
                    foreach(var camera in handoffVisual.GetComponentsInChildren<Camera>())camera.enabled=false;
                    handoffVisual.transform.localPosition=Vector3.zero;
                    var bounds=new Bounds(handoffVisual.transform.position,Vector3.zero);
                    foreach(var r in handoffVisual.GetComponentsInChildren<Renderer>())bounds.Encapsulate(r.bounds);
                    handoffVisual.transform.localScale*=.32f/Mathf.Max(.01f,bounds.size.magnitude);
                    var visible=handoffVisual.GetComponentsInChildren<Renderer>();
                    if(visible.Length>0){var centered=visible[0].bounds;foreach(var r in visible)centered.Encapsulate(r.bounds);handoffVisual.transform.position+=guard.Hand.position-centered.center;}
                }
                guard.SetGesture(GuardPresentation.Gesture.ShoulderTap,look.PlayerCamera.position-look.PlayerCamera.up*.45f+look.PlayerCamera.forward*.35f);
                yield return new WaitForSeconds(.35f);
                yield return Focus(guard.HandPosition,.35f);
                yield return new WaitForSeconds(.4f);
                if(!inventory.TryAddItem(flashlight))
                {
                    if(handoffVisual)Destroy(handoffVisual);guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
                    yield return GuardSays(("Túi đầy rồi. Cất bớt đồ rồi quay lại lấy đèn nhé.","Your bag's full. Make some space, then come back for the flashlight."));yield break;
                }
            }
            if(handoffVisual)Destroy(handoffVisual);guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
            Run.guardFlashlightGiven=true;
            if(looseFlashlight){PersistentWorldObject.MarkRemoved(looseFlashlight.PersistenceRoot);looseFlashlight.PersistenceRoot.SetActive(false);}
            yield return Focus(guard.FacePosition,.35f);
        }
        private void FacePlayer()
        {var direction=Vector3.ProjectOnPlane(player.transform.position-guard.transform.position,Vector3.up);if(direction.sqrMagnitude>.001f)guard.transform.rotation=Quaternion.LookRotation(direction);}
        private IEnumerator StepAsideFromNotebook()
        {
            Vector3 start=guard.transform.position,direction=Vector3.ProjectOnPlane(start-notebook.transform.position,Vector3.up).normalized;
            for(float time=0;time<1&&Vector3.ProjectOnPlane(guard.transform.position-start,Vector3.up).magnitude<.9f;time+=Time.deltaTime)
            {guard.SetWalking(walkSpeed);guardCapsule.Move((direction*walkSpeed+Vector3.down*2)*Time.deltaTime);yield return null;}
            guard.SetWalking(0);FacePlayer();
        }
        private void FollowEvictedPlayer()
        {
            Vector3 direction=Vector3.ProjectOnPlane(player.transform.position-player.transform.forward*.95f-guard.transform.position,Vector3.up);
            guardCapsule.Move(Vector3.ClampMagnitude(direction,walkSpeed*Time.deltaTime)+Vector3.down*2*Time.deltaTime);
            guard.transform.rotation=player.transform.rotation;guard.SetWalking(walkSpeed);
            guard.SetGesture(GuardPresentation.Gesture.ShoulderTap,player.transform.position-player.transform.forward*.2f+Vector3.up*1.4f);
        }
        private Vector3 FollowEscortTrail()
        {
            if(escortTrail.Count==0){escortTrail.Add(player.transform.position);escortTrail.Add(guard.transform.position);}
            if(Vector3.Distance(escortTrail[escortTrail.Count-1],guard.transform.position)>.15f)escortTrail.Add(guard.transform.position);
            float remaining=5.4f;int i=escortTrail.Count-1;Vector3 target=escortTrail[0];
            for(;i>0;i--)
            {
                float length=Vector3.Distance(escortTrail[i],escortTrail[i-1]);
                if(length>=remaining){target=Vector3.Lerp(escortTrail[i],escortTrail[i-1],remaining/Mathf.Max(.001f,length));break;}
                remaining-=length;
            }
            while(escortTrailCursor<i&&Vector3.ProjectOnPlane(player.transform.position-escortTrail[escortTrailCursor],Vector3.up).magnitude<.35f)escortTrailCursor++;
            return escortTrailCursor<i?escortTrail[escortTrailCursor]:target;
        }
        public bool TryAuthorizeElevator(ElevatorTeleporter lift,Transform passenger)
        {
            if(Run?.currentDay!=1||OrientationStep==0||groundElevators==null||!groundElevators.Contains(lift))return true;
            if(OrientationStep<3||!Run.guardFlashlightGiven)
            {
                if(Time.time>=nextCartReminder){nextCartReminder=Time.time+4;PlayerDialogueUI.ShowConversation(GuardName,(GameLocalization.Pair("Cậu nói chuyện với tôi và lấy đủ đồ trước đã nhé.","Talk to me and get your equipment first."),false));}
                return false;
            }
            if(cart&&cart.HasAllTools&&lift.IsInsideCabin(cart.BodyCenter))return true;
            if(Time.time>=nextCartReminder)
            {
                nextCartReminder=Time.time+5;
                PlayerDialogueUI.ShowConversation(GuardName,(GameLocalization.Pair("Cậu không đem xe dụng cụ theo thì dọn kiểu gì?","How are you going to clean without your equipment cart?"),false),
                    (GameLocalization.Pair("Đẩy nó vào thang máy đi.","Bring it into the elevator."),false));
            }
            return false;
        }
        private void LeftCampus()
        {
            guardPostedDay=0;
            if(groundElevators!=null)arrivedWorkElevator=groundElevators.Select(l=>l?l.DestinationElevator:null).FirstOrDefault(l=>l&&l.IsInsideCabin(capsule.bounds.center));
            if(Run!=null&&Run.currentDay==1&&OrientationStep>=3)Run.guardOrientationStep=4;
            if(guard)guard.gameObject.SetActive(false);
            if(cart){cart.PrioritizePushing=false;cart.FollowPlayerBodyHeading=false;}
        }
        private void WorkFloorExited()
        {
            if(Run?.currentDay!=1||Run.firstWorkFloorLookSeen||OrientationStep<4||IsPlaying)return;
            workFloorLookPending=true;
        }
        private bool CanLookAroundWorkFloor()
        {
            if(Run?.currentDay!=1||Run.firstWorkFloorLookSeen||OrientationStep<4||!capsule||!capsule.enabled||Time.timeScale<=0)return false;
            if(!arrivedWorkElevator&&groundElevators!=null)
                arrivedWorkElevator=groundElevators.Select(l=>l?l.DestinationElevator:null).Where(l=>l).OrderBy(l=>Vector3.Distance(l.transform.position,player.transform.position)).FirstOrDefault();
            if(!arrivedWorkElevator)return false;
            var door=arrivedWorkElevator.DoorController;
            if(door&&door.IsRideReserved)return false;
            if(player.HasScriptedControls||PlayerDialogueUI.Current?.IsPlaying==true)return false;
            var game=FindFirstObjectByType<DayBootstrapper>();
            if(game&&(!game.IsGameplayActive||game.IsGameplayPaused))return false;
            var cabin=arrivedWorkElevator.GetComponent<Collider>().bounds;
            float distance=Vector3.ProjectOnPlane(capsule.bounds.center-cabin.ClosestPoint(capsule.bounds.center),Vector3.up).magnitude;
            return distance>=hallwayThoughtDistance&&Vector3.ProjectOnPlane(movement.CurrentVelocity,Vector3.up).sqrMagnitude>.04f;
        }
        private void PlayWorkFloorThought()
        {
            Run.firstWorkFloorLookSeen=true;
            PlayerDialogueUI.ShowThought(GameLocalization.Pair("Khu này có hơi ảm đạm thì phải.","This place feels a bit gloomy."),
                GameLocalization.Pair("Thôi cứ làm cho nhanh rồi về.","Let's get the work done and head home."));
        }
    }
}
