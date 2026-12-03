using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    [DefaultExecutionOrder(150)]
    public sealed class GuardPresentation : MonoBehaviour, NightShiftJanitor.Core.Interfaces.IInteractable
    {
        public enum Gesture { None, ShoulderTap, Point }
        [SerializeField] private Animator animator;
        [SerializeField] private Transform head, upperArm, forearm, hand;
        [SerializeField] private Vector3 fingerAxis=Vector3.up;
        private Gesture gesture;
        private Vector3 target;
        private float reachWeight;
        private bool pointing;
        public Animator Animator => animator;
        public Vector3 FacePosition => head ? head.position : transform.position+Vector3.up*2.7f;
        public Vector3 HandPosition => hand ? hand.position : transform.position;
        public Transform Hand => hand;
        public float HoldDuration => 0f;
        public string InteractionPrompt => FindFirstObjectByType<CampusArrivalCutscene>()?.GuardInteractionPrompt ?? string.Empty;
        public void Interact(GameObject interactor) => FindFirstObjectByType<CampusArrivalCutscene>()?.InteractWithGuard(interactor);
        public Vector3 FingerDirection => hand ? hand.TransformDirection(fingerAxis).normalized : transform.forward;
        public void SetWalking(float speed) { if(animator)animator.SetFloat("Speed",speed); }
        public void SetGesture(Gesture value, Vector3 point)
        { gesture=value;if(value!=Gesture.None){target=point;pointing=value==Gesture.Point;}if(animator)animator.SetInteger("Gesture",(int)value); }
        private void LateUpdate()
        {
            if(!upperArm||!forearm||!hand||Time.deltaTime<=0)return;
            reachWeight=Mathf.MoveTowards(reachWeight,gesture==Gesture.None?0:1,Time.deltaTime*5);
            if(reachWeight<=0)return;
            Quaternion a=upperArm.rotation,b=forearm.rotation,h=hand.rotation;
            Vector3 goal=target;
            float length=Vector3.Distance(upperArm.position,forearm.position)+Vector3.Distance(forearm.position,hand.position);
            if(gesture==Gesture.Point)goal=upperArm.position+(target-upperArm.position).normalized*length*.97f;
            SolveArm(upperArm,forearm,hand,goal,transform.right*.5f-Vector3.up);
            if(pointing&&(target-hand.position).sqrMagnitude>.0001f)hand.rotation=Quaternion.FromToRotation(FingerDirection,target-hand.position)*hand.rotation;
            Quaternion solvedA=upperArm.rotation,solvedB=forearm.rotation,solvedHand=hand.rotation;
            upperArm.rotation=Quaternion.Slerp(a,solvedA,reachWeight);
            forearm.rotation=Quaternion.Slerp(b,solvedB,reachWeight);
            hand.rotation=Quaternion.Slerp(h,solvedHand,reachWeight);
        }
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
