using UnityEngine;

namespace NightShiftJanitor.Core
{
    /// <summary>Gentle idle motion only; locomotion and cart poses are owned by the animation workflow.</summary>
    [DefaultExecutionOrder(100)]
    public sealed class ProceduralCharacterBody : MonoBehaviour
    {
        [SerializeField] private Transform[] bones = new Transform[16];
        [SerializeField] private PlayerLook playerLook;
        private Quaternion chestRest, headRest;
        private bool initialized;
        public Transform[] Bones => bones;

        private void Awake()
        {
            InitializePose();
            if (playerLook && playerLook.PlayerCamera && playerLook.PlayerCamera.TryGetComponent(out Camera view))
            {
                int body=LayerMask.NameToLayer("FirstPersonBody"), head=LayerMask.NameToLayer("FirstPersonHead");
                if(body>=0)view.cullingMask|=1<<body;
                if(head>=0)view.cullingMask&=~(1<<head);
            }
        }
        private void InitializePose()
        {
            if(initialized || bones==null || bones.Length<4 || !bones[2] || !bones[3])return;
            chestRest=bones[2].localRotation;headRest=bones[3].localRotation;initialized=true;
        }
        private void LateUpdate(){if(Time.deltaTime>0)Animate();}
        public void Animate()
        {
            InitializePose();if(!initialized)return;
            bones[2].localRotation=chestRest*Quaternion.Euler(Mathf.Sin(Time.time*1.7f)*.5f,0,0);
            bones[3].localRotation=headRest*Quaternion.Euler(0,Mathf.Sin(Time.time*.8f)*.55f,0);
        }
    }
}