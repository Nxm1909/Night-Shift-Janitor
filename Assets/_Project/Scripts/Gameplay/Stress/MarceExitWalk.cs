using System;
using System.Linq;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    [DefaultExecutionOrder(160)]
    public sealed class MarceExitWalk:MonoBehaviour
    {
        private Transform hips;
        private Transform[] legs;
        private Quaternion[] rest;
        private Vector3[] feet;
        private Quaternion[] footRotations;
        private Vector3 hipPosition;
        private float phase,weight,moved;
        public bool HasLegRig=>legs!=null&&legs.All(t=>t);
        public void Initialize()
        {
            foreach(var animator in GetComponentsInChildren<Animator>())animator.enabled=false;
            var nodes=GetComponentsInChildren<Transform>();
            hips=nodes.FirstOrDefault(t=>t.name.EndsWith(" Pelvis",StringComparison.OrdinalIgnoreCase));
            string[] names={" L Thigh"," L Calf"," L Foot"," R Thigh"," R Calf"," R Foot"};
            legs=names.Select(n=>nodes.FirstOrDefault(t=>t.name.EndsWith(n,StringComparison.OrdinalIgnoreCase))).ToArray();
            if(!hips||!HasLegRig){enabled=false;return;}
            var bear=nodes.FirstOrDefault(t=>t.name=="Hmb");var chest=nodes.FirstOrDefault(t=>t.name=="YMr Spine1");
            if(bear&&chest&&bear.gameObject.activeSelf)bear.SetParent(chest,true);
            rest=legs.Select(t=>t.localRotation).ToArray();feet=new[]{transform.InverseTransformPoint(legs[2].position),transform.InverseTransformPoint(legs[5].position)};
            footRotations=new[]{Quaternion.Inverse(transform.rotation)*legs[2].rotation,Quaternion.Inverse(transform.rotation)*legs[5].rotation};hipPosition=hips.localPosition;
        }
        public void Travelled(float distance){phase=Mathf.Repeat(phase+distance/1.1f,1);moved+=distance;}
        private void LateUpdate()
        {
            if(!HasLegRig||!hips||Time.deltaTime<=0)return;
            weight=Mathf.MoveTowards(weight,moved>.0001f?1:0,Time.deltaTime*8);moved=0;
            for(int i=0;i<6;i++)legs[i].localRotation=rest[i];hips.localPosition=hipPosition;
            float span=.638f*weight;
            float a=Vector3.Distance(legs[0].position,legs[1].position),b=Vector3.Distance(legs[1].position,legs[2].position);
            float reach=(a+b)*.99f,vertical=legs[0].position.y-legs[2].position.y;
            hips.position-=Vector3.up*(Mathf.Max(0,vertical-Mathf.Sqrt(Mathf.Max(.01f,reach*reach-span*span*.25f)))+.015f*weight);
            for(int side=0;side<2;side++)
            {
                int index=side*3;float p=Mathf.Repeat(phase+side*.5f,1),z,lift=0;
                if(p<.58f)z=Mathf.Lerp(span*.5f,-span*.5f,p/.58f);
                else{float t=(p-.58f)/.42f;z=Mathf.Lerp(-span*.5f,span*.5f,Mathf.SmoothStep(0,1,t));lift=Mathf.Sin(t*Mathf.PI)*.14f*weight;}
                Vector3 target=transform.TransformPoint(feet[side])+transform.forward*z+Vector3.up*lift;
                Solve(legs[index],legs[index+1],legs[index+2],target,transform.forward);legs[index+2].rotation=transform.rotation*footRotations[side];
            }
        }
        private static void Solve(Transform upper,Transform lower,Transform foot,Vector3 target,Vector3 pole)
        {
            Vector3 origin=upper.position,delta=target-origin;float a=Vector3.Distance(origin,lower.position),b=Vector3.Distance(lower.position,foot.position);
            float distance=Mathf.Clamp(delta.magnitude,Mathf.Abs(a-b)+.001f,a+b-.001f);Vector3 direction=delta.normalized,bend=Vector3.ProjectOnPlane(pole,direction).normalized;
            float along=(a*a+distance*distance-b*b)/(2*distance);Vector3 knee=origin+direction*along+bend*Mathf.Sqrt(Mathf.Max(0,a*a-along*along));
            upper.rotation=Quaternion.FromToRotation(lower.position-origin,knee-origin)*upper.rotation;lower.rotation=Quaternion.FromToRotation(foot.position-lower.position,target-lower.position)*lower.rotation;
        }
    }
}
