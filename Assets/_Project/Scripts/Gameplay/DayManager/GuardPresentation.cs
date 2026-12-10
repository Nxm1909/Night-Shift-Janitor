using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    [DefaultExecutionOrder(150)]
    public sealed class GuardPresentation : MonoBehaviour, NightShiftJanitor.Core.Interfaces.IInteractable
    {
        public enum Gesture { None, ShoulderTap, Point, Grab }
        [SerializeField] private Animator animator;
        [SerializeField] private Transform head, upperArm, forearm, hand;
        [SerializeField] private Vector3 fingerAxis=Vector3.up;
        [Header("Head Look")]
        [SerializeField] private bool lookAtPlayer = true;
        [SerializeField, Min(.1f)] private float headLookDistance = 10f;
        [SerializeField, Range(0f, 90f)] private float headMaximumYaw = 70f;
        [SerializeField, Range(0f, 60f)] private float headMaximumPitch = 30f;
        [SerializeField, Min(1f)] private float headTurnSpeed = 160f;
        private NightShiftJanitor.Core.PlayerController lookPlayer;
        private Transform lookView;
        private Quaternion headOffset = Quaternion.identity, headAnimationPose, headAppliedPose;
        private bool headPoseApplied;
        private Gesture gesture;
        private Vector3 target;
        private float reachWeight;
        private bool pointing;
        private Transform contactUpper, contactForearm, contactHand;
        private Transform leftUpper, leftForearm, leftHand, rightUpper, rightForearm, rightHand;
        private float armSide = 1f;
        private Transform chest;
        // The arm of the person being led by the hand: it reaches forward to meet the guard's grip.
        private Transform partnerBody, partnerUpper, partnerForearm, partnerHand;
        [Header("Footsteps")]
        [Tooltip("The same step recordings as the player's, played in turn (left, right).")]
        [SerializeField] private AudioClip[] footstepClips = System.Array.Empty<AudioClip>();
        [SerializeField, Range(0f, 1f)] private float footstepVolume = 1f;
        [Tooltip("A grown man: the player's steps played a touch lower.")]
        [SerializeField, Range(.8f, 1.1f)] private float footstepPitch = .94f;
        [Tooltip("Normalized left/right heel-strike times of the Walk clip.")]
        [SerializeField] private Vector2 walkContactPhases = new Vector2(0f, .5f);
        [Tooltip("Normalized left/right foot-landing times of the Run clip.")]
        [SerializeField] private Vector2 runContactPhases = new Vector2(.45f, .94f);
        [SerializeField, Min(1f)] private float footstepMaxDistance = 22f;
        private AudioSource footstepSource;
        private Vector3 lastStepPosition;
        private float previousStepPhase;
        private int previousStepState;
        private bool trackingSteps;
        private int lastStepClip = -1;
        private static readonly int WalkState = Animator.StringToHash("Base Layer.Walk"), RunState = Animator.StringToHash("Base Layer.Run");
        internal int PlayedFootsteps { get; private set; }
        [Header("Leading by the hand")]
        [SerializeField, Range(0f, 45f)] private float grabChestTwist = 22f;
        [SerializeField, Range(0f, 20f)] private float grabForwardLean = 7f;
        public Animator Animator => animator;
        public Vector3 FacePosition => head ? head.position : transform.position+Vector3.up*2.7f;
        public Vector3 HandPosition => hand ? hand.position : transform.position;
        public Transform Hand => hand;
        public Vector3 RightShoulderPosition => upperArm ? upperArm.position : transform.position;
        public float ArmReach => upperArm && forearm && hand
            ? Vector3.Distance(upperArm.position,forearm.position)+Vector3.Distance(forearm.position,hand.position) : 0f;
        public float HoldDuration => 0f;
        public string InteractionPrompt => NightShiftJanitor.Core.SceneLookup.Find<CampusArrivalCutscene>()?.GuardInteractionPrompt ?? string.Empty;
        public void Interact(GameObject interactor) => NightShiftJanitor.Core.SceneLookup.Find<CampusArrivalCutscene>()?.InteractWithGuard(interactor);
        public Vector3 FingerDirection => hand ? hand.TransformDirection(fingerAxis).normalized : transform.forward;
        /// <summary>Ground speed the Walk clip covers at normal playback (GuardWalkClipBuilder builds it to this).</summary>
        public const float WalkClipSpeed = 2.6f;
        private const float RunClipSpeed = 5.2f;
        private float locomotionTarget, locomotionSpeed;
        private bool locomotionRun = true;
        public Transform Head => head ? head : transform;
        /// <summary>
        /// The guard's ground speed this frame. The Animator follows it with a short deceleration, so a frame where the
        /// capsule catches on a step edge does not drop him into Idle (the crossed-arms pose) mid-walk.
        /// </summary>
        public void SetWalking(float speed, bool allowRun = true)
        {
            locomotionTarget=Mathf.Max(0f,speed);locomotionRun=allowRun;
        }
        private void Update()
        {
            if(!animator)return;
            float dt=Time.deltaTime;
            // Speeding up is immediate; slowing down takes ~0.2 s from a walk, about one footfall.
            locomotionSpeed=locomotionTarget>=locomotionSpeed?locomotionTarget:Mathf.MoveTowards(locomotionSpeed,locomotionTarget,12f*dt);
            float speed=locomotionSpeed;
            animator.SetFloat("Speed",locomotionRun ? speed : Mathf.Min(speed,2.4f));
            // Play the clip at the rate its feet cover the ground, so the planted foot does not skate.
            bool running=locomotionRun&&speed>3.6f;
            animator.speed=speed>.1f?Mathf.Clamp(speed/(running?RunClipSpeed:WalkClipSpeed),running?.65f:.5f,1.5f):1f;
        }
        private void Awake()
        {
            contactUpper=upperArm;contactForearm=forearm;contactHand=hand;
            foreach(var bone in GetComponentsInChildren<Transform>(true))
            {
                switch(bone.name)
                {
                    case "UpperArm.L": leftUpper=bone;break;
                    case "Forearm.L": leftForearm=bone;break;
                    case "Hand.L": leftHand=bone;break;
                    case "UpperArm.R": rightUpper=bone;break;
                    case "Forearm.R": rightForearm=bone;break;
                    case "Hand.R": rightHand=bone;break;
                    case "Chest": chest=bone;break;
                }
            }
        }
        /// <summary>
        /// The other person's arm (upper arm, forearm, hand) while the guard leads them by the hand: both arms reach
        /// toward a grip between the two shoulders instead of the guard's arm stretching for a wrist hanging out of reach.
        /// Pass null to let go.
        /// </summary>
        public void SetGrabPartner(Transform body, Transform upper, Transform lower, Transform end)
        {
            bool valid=body&&upper&&lower&&end;
            partnerBody=valid?body:null;partnerUpper=valid?upper:null;partnerForearm=valid?lower:null;partnerHand=valid?end:null;
        }
        public void SetGesture(Gesture value, Vector3 point)
        {
            if(value==Gesture.Grab&&gesture==Gesture.Grab){target=point;return;}
            gesture=value;
            if(value!=Gesture.None)
            {
                target=point;pointing=value==Gesture.Point;
                bool right=Vector3.Dot(point-transform.position,transform.right)>=0f;
                if((pointing||value==Gesture.Grab)&&leftUpper&&leftForearm&&leftHand&&rightUpper&&rightForearm&&rightHand)
                {
                    // Pick the arm by where its shoulder actually is: the rig's .L/.R names are mirrored.
                    bool rightBoneOnRight=Vector3.Dot(rightUpper.position-leftUpper.position,transform.right)>=0f;
                    bool useRightBone=right==rightBoneOnRight;
                    upperArm=useRightBone?rightUpper:leftUpper;forearm=useRightBone?rightForearm:leftForearm;hand=useRightBone?rightHand:leftHand;
                    armSide=right?1f:-1f;
                }
                else {upperArm=contactUpper;forearm=contactForearm;hand=contactHand;armSide=upperArm&&Vector3.Dot(upperArm.position-transform.position,transform.right)<0?-1f:1f;}
            }
            // The authored Point clip keys only the left arm. Build the directional
            // gesture over idle so the unused arm does not sweep across the torso.
            if(animator)animator.SetInteger("Gesture",value==Gesture.Point||value==Gesture.Grab?0:(int)value);
        }
        private void LateUpdate()
        {
            UpdateFootsteps();
            UpdateHeadLook();
            if(!upperArm||!forearm||!hand||Time.deltaTime<=0)return;
            reachWeight=Mathf.MoveTowards(reachWeight,gesture==Gesture.None?0:1,Time.deltaTime*5);
            if(reachWeight<=0)return;
            Quaternion a=upperArm.rotation,b=forearm.rotation,h=hand.rotation;
            Vector3 goal=target;
            if(gesture==Gesture.Grab&&partnerUpper)goal=LeadByHand();
            float length=Vector3.Distance(upperArm.position,forearm.position)+Vector3.Distance(forearm.position,hand.position);
            if(gesture==Gesture.Point)goal=upperArm.position+(target-upperArm.position).normalized*length*.97f;
            SolveArm(upperArm,forearm,hand,goal,transform.right*(armSide*.5f)-Vector3.up);
            if(pointing&&(target-hand.position).sqrMagnitude>.0001f)hand.rotation=Quaternion.FromToRotation(FingerDirection,target-hand.position)*hand.rotation;
            Quaternion solvedA=upperArm.rotation,solvedB=forearm.rotation,solvedHand=hand.rotation;
            upperArm.rotation=Quaternion.Slerp(a,solvedA,reachWeight);
            forearm.rotation=Quaternion.Slerp(b,solvedB,reachWeight);
            hand.rotation=Quaternion.Slerp(h,solvedHand,reachWeight);
        }
        /// <summary>
        /// Pulling someone along: the chest turns toward the gripping arm and leans into the walk, so that shoulder sits
        /// back; then the grip is placed between the two shoulders, split by arm length, a little below them, and the
        /// partner's arm reaches it (elbow down and out). Returns the guard's hand goal.
        /// </summary>
        private Vector3 LeadByHand()
        {
            if(chest)
            {
                Quaternion turn=Quaternion.AngleAxis(armSide*grabChestTwist*reachWeight,transform.up)*
                    Quaternion.AngleAxis(grabForwardLean*reachWeight,transform.right);
                chest.rotation=turn*chest.rotation;
            }
            Vector3 guardShoulder=upperArm.position,partnerShoulder=partnerUpper.position;
            float guardArm=Vector3.Distance(upperArm.position,forearm.position)+Vector3.Distance(forearm.position,hand.position);
            float partnerArm=Vector3.Distance(partnerUpper.position,partnerForearm.position)+Vector3.Distance(partnerForearm.position,partnerHand.position);
            Vector3 between=partnerShoulder-guardShoulder;
            float span=between.magnitude;
            if(span<.001f||guardArm+partnerArm<.001f)return target;
            // The lowest point both hands reach with the arms nearly straight: the guard's arm angles back and down,
            // the partner's forward and down, the grip at hip height between them (never a handshake at shoulder level).
            float r1=guardArm*.92f,r2=partnerArm*.92f;
            Vector3 axis=between/span;
            Vector3 grip;
            if(span>=r1+r2||span<=Mathf.Abs(r1-r2))grip=guardShoulder+between*(guardArm/(guardArm+partnerArm));
            else
            {
                float along=(span*span+r1*r1-r2*r2)/(2f*span);
                float radius=Mathf.Sqrt(Mathf.Max(0f,r1*r1-along*along));
                Vector3 down=Vector3.ProjectOnPlane(-transform.up,axis);
                if(down.sqrMagnitude<.0001f)down=Vector3.ProjectOnPlane(-transform.forward,axis);
                grip=guardShoulder+axis*along+down.normalized*radius;
            }
            Quaternion pa=partnerUpper.rotation,pb=partnerForearm.rotation,ph=partnerHand.rotation;
            float side=Vector3.Dot(partnerShoulder-partnerBody.position,partnerBody.right)>=0f?1f:-1f;
            SolveArm(partnerUpper,partnerForearm,partnerHand,grip,partnerBody.right*(side*.6f)-Vector3.up);
            partnerUpper.rotation=Quaternion.Slerp(pa,partnerUpper.rotation,reachWeight);
            partnerForearm.rotation=Quaternion.Slerp(pb,partnerForearm.rotation,reachWeight);
            partnerHand.rotation=Quaternion.Slerp(ph,partnerHand.rotation,reachWeight);
            target=grip;
            return grip;
        }
        /// <summary>
        /// Same scheme as the player's steps: a sound when a foot lands in the Walk/Run clip (so it stays in time with
        /// the legs at any playback speed: escorting, dragging, running), the recordings played in turn. In 3D at the guard.
        /// </summary>
        private void UpdateFootsteps()
        {
            Vector3 position=transform.position;
            float moved=Vector3.ProjectOnPlane(position-lastStepPosition,Vector3.up).magnitude;
            lastStepPosition=position;
            bool canPlay=animator&&animator.isActiveAndEnabled&&Time.deltaTime>0f&&!AudioListener.pause;
            var state=canPlay?animator.GetCurrentAnimatorStateInfo(0):default;
            int stateHash=canPlay?state.fullPathHash:0;
            // Walking in place (no ground covered) or a teleport (placing the guard) is not a step.
            float speed=canPlay?moved/Time.deltaTime:0f;
            if(!canPlay||(stateHash!=WalkState&&stateHash!=RunState)||speed<.15f||moved>2f)
            {trackingSteps=false;return;}
            float phase=state.normalizedTime;
            if(!trackingSteps||stateHash!=previousStepState||phase<previousStepPhase||phase-previousStepPhase>2f)
            {trackingSteps=true;previousStepState=stateHash;previousStepPhase=phase;return;}
            Vector2 contacts=stateHash==RunState?runContactPhases:walkContactPhases;
            bool landed=Crossed(previousStepPhase,phase,contacts.x)||Crossed(previousStepPhase,phase,contacts.y);
            previousStepPhase=phase;
            if(landed)PlayFootstep(stateHash==RunState);
        }
        private void PlayFootstep(bool running)
        {
            var set=footstepClips;
            if(set==null||set.Length==0)return;
            if(!footstepSource)
            {
                footstepSource=gameObject.AddComponent<AudioSource>();
                footstepSource.playOnAwake=false;footstepSource.loop=false;footstepSource.dopplerLevel=0f;
                // Fully 3D, but a soft logarithmic falloff: clear next to the player, still audible across the yard.
                footstepSource.spatialBlend=1f;footstepSource.spread=40f;
                footstepSource.rolloffMode=AudioRolloffMode.Logarithmic;footstepSource.minDistance=2.5f;
                footstepSource.maxDistance=footstepMaxDistance;
            }
            int pick=(lastStepClip+1)%set.Length;
            lastStepClip=pick;
            if(!set[pick])return;
            footstepSource.pitch=footstepPitch;
            footstepSource.PlayOneShot(set[pick],footstepVolume*(running?1f:.85f));
            PlayedFootsteps++;
        }
        private static bool Crossed(float before,float after,float contact)=>Mathf.FloorToInt(after-contact)>Mathf.FloorToInt(before-contact);
        private void UpdateHeadLook()
        {
            if(!head||Time.deltaTime<=0)return;
            ClearHeadOffset();
            if(!lookPlayer)lookPlayer=NightShiftJanitor.Core.SceneLookup.Find<NightShiftJanitor.Core.PlayerController>();
            if(!lookView&&lookPlayer)lookView=lookPlayer.GetComponent<NightShiftJanitor.Core.PlayerLook>()?.PlayerCamera;
            Quaternion desired=Quaternion.identity;
            if(lookAtPlayer&&lookPlayer&&lookView&&
                (lookPlayer.transform.position-transform.position).sqrMagnitude<=headLookDistance*headLookDistance)
            {
                Vector3 direction=Quaternion.Inverse(transform.rotation)*(lookView.position-head.position);
                float yaw=Mathf.Atan2(direction.x,direction.z)*Mathf.Rad2Deg;
                float pitch=-Mathf.Atan2(direction.y,new Vector2(direction.x,direction.z).magnitude)*Mathf.Rad2Deg;
                // Walking, a person mostly looks where he is going: only glance at someone near the front of
                // the view, and with less neck twist, instead of craning sideways over the shoulder every step.
                float walking=Mathf.InverseLerp(.3f,1.5f,locomotionSpeed);
                float window=Mathf.Lerp(120f,75f,walking),maxYaw=Mathf.Lerp(headMaximumYaw,35f,walking);
                // Let a player walking behind leave the guard's view instead of twisting the neck backwards.
                if(Mathf.Abs(yaw)<window)
                    desired=Quaternion.Euler(Mathf.Clamp(pitch,-headMaximumPitch,headMaximumPitch),
                        Mathf.Clamp(yaw,-maxYaw,maxYaw),0f);
            }
            headOffset=Quaternion.RotateTowards(headOffset,desired,headTurnSpeed*Time.deltaTime);
            headAnimationPose=head.localRotation;
            Quaternion worldOffset=transform.rotation*headOffset*Quaternion.Inverse(transform.rotation);
            head.rotation=worldOffset*head.rotation;
            headAppliedPose=head.localRotation;
            headPoseApplied=true;
        }
        private void ClearHeadOffset()
        {
            // Some clips leave the head unkeyed. Remove only our own last pose so it cannot accumulate.
            if(headPoseApplied&&head&&Quaternion.Angle(head.localRotation,headAppliedPose)<.01f)
                head.localRotation=headAnimationPose;
            headPoseApplied=false;
        }
        private void OnDisable(){ClearHeadOffset();headOffset=Quaternion.identity;locomotionTarget=locomotionSpeed=0f;}
        private static void SolveArm(Transform upper,Transform lower,Transform end,Vector3 goal,Vector3 pole)
        {
            Vector3 origin=upper.position,delta=goal-origin;
            float a=Vector3.Distance(origin,lower.position),b=Vector3.Distance(lower.position,end.position);
            if(a<.0001f||b<.0001f||delta.sqrMagnitude<.0001f)return;
            float distance=Mathf.Clamp(delta.magnitude,Mathf.Abs(a-b)+.001f,a+b-.001f);
            Vector3 direction=delta.normalized,bend=Vector3.ProjectOnPlane(pole,direction).normalized;
            if(bend.sqrMagnitude<.001f)bend=Vector3.Cross(direction,Vector3.forward).normalized;
            float along=(a*a+distance*distance-b*b)/(2*distance);
            Vector3 elbow=origin+direction*along+bend*Mathf.Sqrt(Mathf.Max(0,a*a-along*along));
            upper.rotation=Quaternion.FromToRotation(lower.position-origin,elbow-origin)*upper.rotation;
            lower.rotation=Quaternion.FromToRotation(end.position-lower.position,goal-lower.position)*lower.rotation;
        }
    }
}
