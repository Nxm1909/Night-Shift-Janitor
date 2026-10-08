using System;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;

public static class ValidateElevatorGuidance
{
    static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Set(object obj,string field,object value)=>obj.GetType().GetField(field,Flags).SetValue(obj,value);
    static void Call(object obj,string method)=>obj.GetType().GetMethod(method,Flags).Invoke(obj,null);
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    public static string Test()
    {
        Require(!Application.isPlaying,"Run isolated test outside Play Mode.");
        var material=UnityEngine.Object.FindObjectsByType<GuidanceTarget>(FindObjectsSortMode.None).Select(t=>new SerializedObject(t).FindProperty("outlineMaterial").objectReferenceValue as Material).First(m=>m!=null);
        var previous=GuidanceTarget.Targets.ToArray();
        var root=new GameObject("GuidanceSequenceProbe"); root.transform.position=new Vector3(10000,10000,10000);
        GuidanceTarget Make(string name,GuidanceRole role)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);go.name=name;go.transform.SetParent(root.transform,false);
            var t=go.AddComponent<GuidanceTarget>();Set(t,"role",role);Set(t,"outlineMaterial",material);Call(t,"Start");GuidanceTarget.Targets.Add(t);return t;
        }
        try
        {
            GuidanceTarget.Targets.Clear();
            var note=Make("Note",GuidanceRole.Note); var cartTarget=Make("Cart",GuidanceRole.Cart);
            var cabinTarget=Make("SelectedCabin",GuidanceRole.Elevator); var wrong=Make("WrongCabin",GuidanceRole.Elevator);
            var buttonTarget=Make("SelectedButton",GuidanceRole.ElevatorButton);var doorTarget=Make("Door",GuidanceRole.Door);
            var elevator=cabinTarget.gameObject.AddComponent<ElevatorTeleporter>();
            var trigger=cabinTarget.GetComponent<BoxCollider>();trigger.isTrigger=true;trigger.size=Vector3.one*4;
            wrong.gameObject.AddComponent<ElevatorTeleporter>();
            var button=buttonTarget.gameObject.AddComponent<ElevatorButtonInteract>();Set(button,"elevator",elevator);
            var cart=cartTarget.gameObject.AddComponent<PushableCart>();Call(cart,"Awake");
            var door=doorTarget.gameObject.AddComponent<InteractableDoor>();
            var mission=root.AddComponent<MissionSystem>();var guide=root.AddComponent<DayGuidance>();
            Set(guide,"mission",mission);Set(guide,"cart",cart);Set(guide,"elevator",elevator);Set(guide,"door",door);Call(guide,"Awake");
            void Tick(GuidanceTarget expected)
            {
                Set(guide,"_nextRefresh",0f);Call(guide,"Update");
                foreach(var target in GuidanceTarget.Targets)
                    Require(target.OutlineRenderers.Any(r=>r.gameObject.activeSelf)==(target==expected),"Wrong highlight: "+target.name+" at stage "+guide.Stage);
            }
            Physics.SyncTransforms();
            Set(cart,"_player",root.transform);Tick(note);Require(guide.Stage==1,"Pushing before accepting skips note.");
            Set(cart,"_player",null);Set(mission,"<IsAccepted>k__BackingField",true);Tick(cartTarget);
            Set(cart,"_player",root.transform);Tick(cabinTarget);Require(guide.Stage==2,"No cabin guidance.");
            Call(guide,"OnTravelled");Require(guide.Stage==2,"Early trip skipped the cart-in-cabin stage.");
            cart.Release();cart.GetComponent<Rigidbody>().position=root.transform.position+Vector3.forward*10;Physics.SyncTransforms();Tick(cabinTarget);
            cart.GetComponent<Rigidbody>().position=trigger.bounds.center;Physics.SyncTransforms();Tick(buttonTarget);Require(guide.Stage==3,"Releasing inside does not highlight button.");
            Set(cart,"_player",root.transform);Tick(cabinTarget);cart.Release();Tick(buttonTarget);
            Call(guide,"OnTravelled");Tick(doorTarget);Require(guide.Stage==4,"Trip does not highlight door.");
            door.Open();Tick(null);Require(guide.Stage==5,"Open door does not enable objective stage.");
            return "PASS: note -> cart -> only selected cabin -> button only after release inside -> door -> objectives; taking cart out restores cabin highlight; early travel cannot skip stage.";
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);GuidanceTarget.Targets.Clear();GuidanceTarget.Targets.AddRange(previous);Physics.SyncTransforms();
        }
    }
}
