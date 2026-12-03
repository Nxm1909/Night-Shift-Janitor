using System;
using System.Collections.Generic;
using System.Linq;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;

public static class CampusOrientationSetup
{
    static Transform[] ignored;
    static readonly Dictionary<Vector2Int,Vector3?> floor=new();
    public static void Apply()
    {
        var scene=EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var arrival=Object.FindFirstObjectByType<CampusArrivalCutscene>();var guard=Object.FindFirstObjectByType<GuardPresentation>();
        var player=Object.FindFirstObjectByType<PlayerController>();var cart=Object.FindFirstObjectByType<PushableCart>();
        var lifts=Object.FindObjectsByType<ElevatorTeleporter>(FindObjectsSortMode.None).Where(e=>e.transform.position.x>-100&&e.DestinationElevator).OrderBy(e=>e.transform.position.x).ToArray();
        ignored=new[]{player.transform,guard.transform,cart.transform};floor.Clear();Physics.SyncTransforms();
        var start=Nearest(cart.transform.position+Vector3.back*4,5);
        Vector3[] best=null;ElevatorTeleporter chosen=null;
        foreach(var lift in lifts)
        {
            var bounds=lift.GetComponent<Collider>().bounds;
            Debug.Log($"ORIENTATION_LIFT_ROOT {lift.DoorController.transform.position} forward={lift.DoorController.transform.forward}");
            foreach(var delta in new[]{Vector3.forward*7,Vector3.back*7,Vector3.left*6,Vector3.right*6})
            {
                Vector3[] path=null;
                try{var end=Nearest(new Vector3(bounds.center.x,2.5f,bounds.center.z)+delta,3);path=Route(start,end);}
                catch(Exception e){Debug.Log("ORIENTATION_ROUTE_CANDIDATE "+e.Message);}
                if(path==null)continue;
                if(best==null||Length(path)<Length(best)){best=path;chosen=lift;}
                break;
            }
        }
        if(best==null)throw new Exception("No safe cart-width route from the notebook to the elevator lobby.");
        var data=new SerializedObject(arrival);
        data.FindProperty("cart").objectReferenceValue=cart;
        var flashlight=AssetDatabase.LoadAssetAtPath<ItemDataSO>("Assets/_Project/Settings/Items/UsableItems/FlashLight.asset");
        data.FindProperty("flashlight").objectReferenceValue=flashlight;
        var pickup=Object.FindObjectsByType<WorldItemPickup>(FindObjectsSortMode.None).FirstOrDefault(p=>p.ItemData==flashlight);
        data.FindProperty("looseFlashlight").objectReferenceValue=pickup;
        var array=data.FindProperty("groundElevators");array.arraySize=lifts.Length;for(int i=0;i<lifts.Length;i++)array.GetArrayElementAtIndex(i).objectReferenceValue=lifts[i];
        SetPoints(data,"elevatorPath",best);
        var entrance=arrival.EntrancePath;var eviction=Route(Nearest(entrance.Last(),2),Nearest(entrance.First()+Vector3.forward*7,2));
        SetPoints(data,"evictionPath",eviction);data.ApplyModifiedPropertiesWithoutUndo();
        var guidance=Object.FindFirstObjectByType<DayGuidance>();
        if(guidance)
        {
            var guideData=new SerializedObject(guidance);var root=chosen.DoorController.transform;
            guideData.FindProperty("elevator").objectReferenceValue=chosen;
            guideData.FindProperty("rideButton").objectReferenceValue=root.GetComponentsInChildren<ElevatorButtonInteract>(true).First(b=>b.ControlledElevator==chosen);
            guideData.FindProperty("callButton").objectReferenceValue=root.GetComponentInChildren<ElevatorCallButtonInteract>(true);
            guideData.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(guidance);
        }
        guard.gameObject.layer=LayerMask.NameToLayer("Interactable");EditorUtility.SetDirty(guard.gameObject);
        if(pickup)Debug.Log("ORIENTATION_LOOSE_FLASHLIGHT "+pickup.name);
        EditorUtility.SetDirty(arrival);EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
        Debug.Log($"ORIENTATION_CONFIGURED elevator={chosen.name} length={Length(best):F1} points={string.Join(";",best.Select(p=>p.ToString("F2")))} eviction={string.Join(";",eviction.Select(p=>p.ToString("F2")))}");
    }
    static void SetPoints(SerializedObject data,string name,Vector3[] values)
    {var p=data.FindProperty(name);p.arraySize=values.Length;for(int i=0;i<values.Length;i++)p.GetArrayElementAtIndex(i).vector3Value=values[i];}
    static bool Ignore(Collider c)=>ignored.Any(t=>c.transform.IsChildOf(t));
    static Vector3? Floor(Vector2Int key)
    {
        if(floor.TryGetValue(key,out var known))return known;
        foreach(var hit in Physics.RaycastAll(new Vector3(key.x*.5f,6,key.y*.5f),Vector3.down,8,~0,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance))
        {
            if(Ignore(hit.collider)||hit.normal.y<.75f||hit.point.y>3.3f)continue;
            var p=hit.point;
            // The courtyard needs room for the cart to turn. At the main building's
            // stairs the guard's upright clearance is checked separately from the
            // cart's existing step-up/support solver, which can straddle treads.
            bool blocked=p.z> -145?
                Physics.OverlapBox(p+Vector3.up*1.9f,new Vector3(2.1f,1.35f,2.1f),Quaternion.identity,~0,QueryTriggerInteraction.Ignore).Any(c=>!Ignore(c)):
                Physics.OverlapCapsule(p+Vector3.up*1.3f,p+Vector3.up*2.45f,.7f,~0,QueryTriggerInteraction.Ignore).Any(c=>!Ignore(c));
            if(blocked)continue;
            return floor[key]=p;
        }
        return floor[key]=null;
    }
    static Vector2Int Nearest(Vector3 p,int radius)
    {
        var origin=new Vector2Int(Mathf.RoundToInt(p.x*2),Mathf.RoundToInt(p.z*2));radius*=2;
        return Enumerable.Range(-radius,radius*2+1).SelectMany(x=>Enumerable.Range(-radius,radius*2+1).Select(z=>origin+new Vector2Int(x,z)))
            .Where(c=>Floor(c).HasValue).OrderBy(c=>Vector3.Distance(Floor(c).Value,p)).DefaultIfEmpty(new Vector2Int(int.MinValue,0)).First() is var best&&best.x!=int.MinValue?best:throw new Exception("No walkable floor near "+p);
    }
    static bool Clear(Vector3 a,Vector3 b)
    {
        var delta=b-a;if(delta.magnitude<.01f)return true;
        var raised=a;raised.y=Mathf.Max(a.y,b.y);
        var target=b;target.y=raised.y;delta=target-raised;
        if(a.z> -145&&b.z> -145)
            return !Physics.BoxCastAll(raised+Vector3.up*1.9f,new Vector3(2.1f,1.35f,2.1f),delta.normalized,Quaternion.identity,delta.magnitude,~0,QueryTriggerInteraction.Ignore).Any(h=>!Ignore(h.collider));
        return !Physics.CapsuleCastAll(raised+Vector3.up*1.3f,raised+Vector3.up*2.45f,.7f,delta.normalized,delta.magnitude,~0,QueryTriggerInteraction.Ignore).Any(h=>!Ignore(h.collider));
    }
    static Vector3[] Route(Vector2Int start,Vector2Int end)
    {
        var queue=new SortedSet<(float Priority,int Serial,Vector2Int Cell)>(Comparer<(float Priority,int Serial,Vector2Int Cell)>.Create((a,b)=>a.Priority!=b.Priority?a.Priority.CompareTo(b.Priority):a.Serial.CompareTo(b.Serial)));int serial=0;queue.Add((0,serial++,start));
        var score=new Dictionary<Vector2Int,float>{{start,0}};var parent=new Dictionary<Vector2Int,Vector2Int>();var closed=new HashSet<Vector2Int>();
        while(queue.Count>0)
        {
            var item=queue.Min;queue.Remove(item);var cell=item.Cell;if(!closed.Add(cell))continue;
            if(cell==end)
            {
                var list=new List<Vector3>{Floor(cell).Value};while(parent.TryGetValue(cell,out var previous)){cell=previous;list.Add(Floor(cell).Value);}list.Reverse();
                var simple=new List<Vector3>{list[0]};int index=0;
                while(index<list.Count-1)
                {
                    int next=index+1;
                    for(int candidate=list.Count-1;candidate>index+1;candidate--)
                    {
                        if(Mathf.Abs(list[index].y-list[candidate].y)>.12f||!Clear(list[index],list[candidate]))continue;
                        bool supported=true;
                        for(float t=0;t<=1;t+=.5f/Mathf.Max(1,Vector3.Distance(list[index],list[candidate])))
                        {var p=Vector3.Lerp(list[index],list[candidate],t);var key=new Vector2Int(Mathf.RoundToInt(p.x*2),Mathf.RoundToInt(p.z*2));if(!Floor(key).HasValue||Mathf.Abs(Floor(key).Value.y-p.y)>.3f){supported=false;break;}}
                        if(supported){next=candidate;break;}
                    }
                    simple.Add(list[next]);index=next;
                }
                return simple.ToArray();
            }
            for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++)
            {
                if(x==0&&z==0)continue;var next=cell+new Vector2Int(x,z);
                if(next.x< -140||next.x>180||next.y< -420||next.y>120||closed.Contains(next))continue;
                var p=Floor(next);if(!p.HasValue||Mathf.Abs(p.Value.y-Floor(cell).Value.y)>.55f)continue;
                if(x!=0&&z!=0&&(!Floor(cell+new Vector2Int(x,0)).HasValue||!Floor(cell+new Vector2Int(0,z)).HasValue))continue;
                if(!Clear(Floor(cell).Value,p.Value))continue;
                float value=score[cell]+(x*z==0?.5f:.707107f)+Mathf.Abs(p.Value.y-Floor(cell).Value.y)*4;
                if(score.TryGetValue(next,out float old)&&value>=old)continue;
                score[next]=value;parent[next]=cell;queue.Add((value+Vector2Int.Distance(next,end)*.5f,serial++,next));
            }
        }
        var nearest=closed.OrderBy(c=>Vector2Int.Distance(c,end)).First();
        throw new Exception($"No route from {Floor(start)} to {Floor(end)}; checked {closed.Count} cells; closest={Floor(nearest)}");
    }
    static float Length(Vector3[] points){float length=0;for(int i=1;i<points.Length;i++)length+=Vector3.Distance(points[i-1],points[i]);return length;}
}
