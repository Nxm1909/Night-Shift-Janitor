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
        public Animator Animator => animator;
        public Vector3 FacePosition => head ? head.position : transform.position+Vector3.up*2.7f;
        public Vector3 HandPosition => hand ? hand.position : transform.position;
        public Transform Hand => hand;
        public Vector3 RightShoulderPosition => upperArm ? upperArm.position : transform.position;
        public float ArmReach => upperArm && forearm && hand
            ? Vector3.Distance(upperArm.position,forearm.position)+Vector3.Distance(forearm.position,hand.position) : 0f;
        public float HoldDuration => 0f;
        public string InteractionPrompt => FindFirstObjectByType<CampusArrivalCutscene>()?.GuardInteractionPrompt ?? string.Empty;
        public void Interact(GameObject interactor) => FindFirstObjectByType<CampusArrivalCutscene>()?.InteractWithGuard(interactor);
        public Vector3 FingerDirection => hand ? hand.TransformDirection(fingerAxis).normalized : transform.forward;
        public void SetWalking(float speed, bool allowRun = true)
        {
            if(!animator)return;
            animator.SetFloat("Speed",allowRun ? speed : Mathf.Min(speed,2.4f));
            float referenceSpeed=allowRun && speed>3.6f?5.2f:2.4f;
            animator.speed=speed>.1f?Mathf.Clamp(speed/referenceSpeed,.65f,1.5f):1f;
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
                }
            }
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
                    upperArm=right?rightUpper:leftUpper;forearm=right?rightForearm:leftForearm;hand=right?rightHand:leftHand;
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
            UpdateHeadLook();
            if(!upperArm||!forearm||!hand||Time.deltaTime<=0)return;
            reachWeight=Mathf.MoveTowards(reachWeight,gesture==Gesture.None?0:1,Time.deltaTime*5);
            if(reachWeight<=0)return;
            Quaternion a=upperArm.rotation,b=forearm.rotation,h=hand.rotation;
            Vector3 goal=target;
            float length=Vector3.Distance(upperArm.position,forearm.position)+Vector3.Distance(forearm.position,hand.position);
            if(gesture==Gesture.Point)goal=upperArm.position+(target-upperArm.position).normalized*length*.97f;
            SolveArm(upperArm,forearm,hand,goal,transform.right*(armSide*.5f)-Vector3.up);
            if(pointing&&(target-hand.position).sqrMagnitude>.0001f)hand.rotation=Quaternion.FromToRotation(FingerDirection,target-hand.position)*hand.rotation;
            Quaternion solvedA=upperArm.rotation,solvedB=forearm.rotation,solvedHand=hand.rotation;
            upperArm.rotation=Quaternion.Slerp(a,solvedA,reachWeight);
            forearm.rotation=Quaternion.Slerp(b,solvedB,reachWeight);
            hand.rotation=Quaternion.Slerp(h,solvedHand,reachWeight);
        }
        private void UpdateHeadLook()
        {
            if(!head||Time.deltaTime<=0)return;
            ClearHeadOffset();
            if(!lookPlayer)lookPlayer=FindFirstObjectByType<NightShiftJanitor.Core.PlayerController>();
            if(!lookView&&lookPlayer)lookView=lookPlayer.GetComponent<NightShiftJanitor.Core.PlayerLook>()?.PlayerCamera;
            Quaternion desired=Quaternion.identity;
            if(lookAtPlayer&&lookPlayer&&lookView&&
                (lookPlayer.transform.position-transform.position).sqrMagnitude<=headLookDistance*headLookDistance)
            {
                Vector3 direction=Quaternion.Inverse(transform.rotation)*(lookView.position-head.position);
                float yaw=Mathf.Atan2(direction.x,direction.z)*Mathf.Rad2Deg;
                float pitch=-Mathf.Atan2(direction.y,new Vector2(direction.x,direction.z).magnitude)*Mathf.Rad2Deg;
                // Let a player walking behind leave the guard's view instead of twisting the neck backwards.
                if(Mathf.Abs(yaw)<120f)
                    desired=Quaternion.Euler(Mathf.Clamp(pitch,-headMaximumPitch,headMaximumPitch),
                        Mathf.Clamp(yaw,-headMaximumYaw,headMaximumYaw),0f);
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
        private void OnDisable(){ClearHeadOffset();headOffset=Quaternion.identity;}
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
