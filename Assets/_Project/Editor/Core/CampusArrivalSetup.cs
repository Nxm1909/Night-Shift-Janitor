using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Animations;
using System.Collections.Generic;
using UnityEngine;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.UI;
using NightShiftJanitor.Scripts.UI;

public static class CampusArrivalSetup
{
    public static void InspectOrientation()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        foreach(var elevator in UnityEngine.Object.FindObjectsByType<NightShiftJanitor.Gameplay.TimeShift.ElevatorTeleporter>(FindObjectsSortMode.None))
            Debug.Log($"ORIENT_ELEVATOR {Path(elevator.transform)} pos={elevator.transform.position:F3} bounds={elevator.GetComponent<Collider>().bounds} forward={elevator.transform.forward:F3} destination={elevator.DestinationElevator?.transform.position}");
        foreach(var cart in UnityEngine.Object.FindObjectsByType<PushableCart>(FindObjectsSortMode.None))Debug.Log($"ORIENT_CART {Path(cart.transform)} pos={cart.transform.position:F3} bounds={cart.GetComponentInChildren<Collider>().bounds}");
        foreach(var guid in AssetDatabase.FindAssets("t:ItemDataSO"))
        {
            var path=AssetDatabase.GUIDToAssetPath(guid);if(path.ToLowerInvariant().Contains("flash"))Debug.Log("ORIENT_FLASHLIGHT "+path);
        }
        foreach(var p in UnityEngine.Object.FindObjectsByType<WorldItemPickup>(FindObjectsSortMode.None))
            if(p.ItemData&&p.ItemData.name.ToLowerInvariant().Contains("flash"))Debug.Log($"ORIENT_PICKUP {Path(p.transform)} pos={p.transform.position:F3}");
    }
    const string Scene="Assets/Scenes/MainScene.unity";
    public static void Inspect()
    {
        EditorSceneManager.OpenScene(Scene);
        foreach(var t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include,FindObjectsSortMode.None))
        {
            string n=t.name.ToLowerInvariant();
            if(n=="guard"||n.Contains("malecharacter")||n.Contains("bench")||n.Contains("ghế")||n=="gate"||n.Contains("book")||n.Contains("notebook")||n=="spawntable")
            {
                Debug.Log($"TARGET {Path(t)} pos={t.position:F3} rot={t.eulerAngles:F2} scale={t.lossyScale:F3}");
                foreach(var c in t.GetComponents<Component>())Debug.Log("COMPONENT "+c.GetType().FullName);
                foreach(var r in t.GetComponentsInChildren<Renderer>(true))
                {
                    Debug.Log($"RENDERER {Path(r.transform)} {r.GetType().Name} bounds={r.bounds} layer={r.gameObject.layer} renderingLayer={r.renderingLayerMask}");
                    foreach(var m in r.sharedMaterials.Where(m=>m))Debug.Log($"MAT {AssetDatabase.GetAssetPath(m)} shader={m.shader.name} base={(m.HasProperty("_BaseColor")?m.GetColor("_BaseColor"):m.color)} emission={(m.HasProperty("_EmissionColor")?m.GetColor("_EmissionColor"):Color.black)} enabled={m.IsKeywordEnabled("_EMISSION")} tex={(m.HasProperty("_BaseMap")?m.GetTexture("_BaseMap"):null)}");
                }
                if(n=="guard"||n.Contains("malecharacter"))foreach(var child in t.GetComponentsInChildren<Transform>(true))Debug.Log($"BONE {Path(child)} local={child.localPosition:F3} rotation={child.localEulerAngles:F1}");
            }
        }
        foreach(var path in new[]{"Assets/_Project/Prefabs/Characters/security/guard.fbx","Assets/_Project/Prefabs/Characters/shopkeeper/MaleCharacter.fbx"})
            foreach(var obj in AssetDatabase.LoadAllAssetsAtPath(path))
                if(obj is AnimationClip clip)Debug.Log($"CLIP {path} name={clip.name} length={clip.length} human={clip.humanMotion}");
        foreach(var m in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            if(m.GetType().Name.Contains("Mission")||m is ShopStation)Debug.Log($"SYSTEM {m.GetType().Name} {Path(m.transform)} pos={m.transform.position:F3}");
    }
    static string Path(Transform t)=>t.parent?Path(t.parent)+"/"+t.name:t.name;
    public static void Apply()
    {
        var scene=EditorSceneManager.OpenScene(Scene);
        var player=UnityEngine.Object.FindFirstObjectByType<PlayerController>();
        var guard=GameObject.Find("guard");if(!guard)throw new Exception("Guard model missing");
        guard.transform.SetPositionAndRotation(new Vector3(43.83f,-.086f,24.092f),Quaternion.identity);guard.transform.localScale=Vector3.one*1.7f;
        var guardSource=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Characters/security/guard.fbx");
        foreach(var t in guardSource.GetComponentsInChildren<Transform>(true))
        {
            string bonePath=AnimationUtility.CalculateTransformPath(t,guardSource.transform);if(bonePath=="")continue;
            var instance=guard.transform.Find(bonePath);if(instance){instance.localPosition=t.localPosition;instance.localRotation=t.localRotation;instance.localScale=t.localScale;}
        }
        var seller=UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include,FindObjectsSortMode.None).Single(t=>t.name=="MaleCharacter");
        var notebook=UnityEngine.Object.FindFirstObjectByType<ShiftNotebook>();
        AlignNotebook(notebook);
        var mat=AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Prefabs/Environment/bench/GasStationPSX.mat");
        int benches=UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None).Count(r=>r.sharedMaterials.Contains(mat));
        mat.DisableKeyword("_EMISSION");mat.SetColor("_EmissionColor",Color.black);mat.globalIlluminationFlags=MaterialGlobalIlluminationFlags.EmissiveIsBlack;EditorUtility.SetDirty(mat);
        Debug.Log($"BENCH_FIX count={benches}; white emission ON (1,1,1) -> OFF (0,0,0); base map/color unchanged");
        ConfigureSeller(seller,scene);
        ConfigureShopUI(scene);
        var animator=guard.GetComponent<Animator>();if(!animator)animator=guard.AddComponent<Animator>();
        var clips=AssetDatabase.LoadAllAssetsAtPath("Assets/_Project/Prefabs/Characters/security/guard.fbx").OfType<AnimationClip>().Where(c=>!c.name.StartsWith("__preview__")).ToArray();
        var idle=clips.Single(c=>c.name.EndsWith("Idle"));var walk=clips.Single(c=>c.name.EndsWith("Walk"));
        var importer=(ModelImporter)AssetImporter.GetAtPath("Assets/_Project/Prefabs/Characters/security/guard.fbx");
        var imported=importer.clipAnimations.Length>0?importer.clipAnimations:importer.defaultClipAnimations;
        foreach(var clip in imported){clip.loopTime=true;clip.lockRootRotation=true;clip.lockRootHeightY=true;clip.lockRootPositionXZ=true;}
        importer.clipAnimations=imported;importer.SaveAndReimport();
        clips=AssetDatabase.LoadAllAssetsAtPath("Assets/_Project/Prefabs/Characters/security/guard.fbx").OfType<AnimationClip>().Where(c=>!c.name.StartsWith("__preview__")).ToArray();
        idle=clips.Single(c=>c.name.EndsWith("Idle"));walk=clips.Single(c=>c.name.EndsWith("Walk"));
        AssetDatabase.DeleteAsset("Assets/_Project/Animations/Guard_Idle.anim");AssetDatabase.DeleteAsset("Assets/_Project/Animations/Guard_Walk.anim");
        string controllerPath="Assets/_Project/Animations/Guard.controller";
        var controller=AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
        if(!controller)controller=AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        foreach(var state in controller.layers[0].stateMachine.states)controller.layers[0].stateMachine.RemoveState(state.state);
        controller.parameters=Array.Empty<AnimatorControllerParameter>();controller.AddParameter("Speed",AnimatorControllerParameterType.Float);controller.AddParameter("Gesture",AnimatorControllerParameterType.Int);
        var machine=controller.layers[0].stateMachine;
        var idleState=machine.AddState("Idle");var walkState=machine.AddState("Walk");idleState.motion=idle;walkState.motion=walk;machine.defaultState=idleState;
        Transition(idleState,walkState,"Speed",AnimatorConditionMode.Greater,.05f);Transition(walkState,idleState,"Speed",AnimatorConditionMode.Less,.05f);
        for(int i=1;i<=2;i++)
        {
            var clip=MakeGestureClip(guard.transform,idle,i==1?"ShoulderTap":"Point");var state=machine.AddState(i==1?"ShoulderTap":"Point");state.motion=clip;
            var transition=machine.AddAnyStateTransition(state);transition.hasExitTime=false;transition.duration=.18f;transition.canTransitionToSelf=false;transition.AddCondition(AnimatorConditionMode.Equals,i,"Gesture");
            Transition(state,idleState,"Gesture",AnimatorConditionMode.Equals,0);
        }
        animator.runtimeAnimatorController=controller;animator.applyRootMotion=false;animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        animator.avatar=AssetDatabase.LoadAllAssetsAtPath("Assets/_Project/Prefabs/Characters/security/guard.fbx").OfType<Avatar>().FirstOrDefault();
        idle.SampleAnimation(guard,0);
        var bounds=BoundsOf(guard.transform);guard.transform.position+=Vector3.up*(-.064f-bounds.min.y);bounds=BoundsOf(guard.transform);
        var capsule=guard.GetComponent<CharacterController>();if(!capsule)capsule=guard.AddComponent<CharacterController>();
        capsule.height=bounds.size.y/guard.transform.lossyScale.y;capsule.radius=.4f/guard.transform.lossyScale.x;capsule.center=guard.transform.InverseTransformPoint(bounds.center);
        capsule.skinWidth=.025f;capsule.stepOffset=.25f;capsule.slopeLimit=45;
        var presentation=guard.GetComponent<GuardPresentation>();if(!presentation)presentation=guard.AddComponent<GuardPresentation>();
        var data=new SerializedObject(presentation);Set(data,"animator",animator);Set(data,"head",Find(guard.transform,"Head"));Set(data,"upperArm",Find(guard.transform,"UpperArm.R"));Set(data,"forearm",Find(guard.transform,"LowerArm.R"));Set(data,"hand",Find(guard.transform,"Hand.R"));data.ApplyModifiedPropertiesWithoutUndo();
        CalibrateHand(guard,presentation);
        var arrival=UnityEngine.Object.FindFirstObjectByType<CampusArrivalCutscene>();if(!arrival)arrival=new GameObject("Campus Arrival Cutscene").AddComponent<CampusArrivalCutscene>();
        Physics.SyncTransforms();
        ignoreRoots=new[]{player.transform,guard.transform,seller};
        var entrance=Route(new Vector2Int(76,43),new Vector2Int(76,31));
        var first=entrance.Last()+new Vector3(-1.5f,0,-2.5f);
        var end=notebook.transform.position+new Vector3(1.3f,0,-1.1f);
        var escort=Route(new Vector2Int(Mathf.RoundToInt(first.x),Mathf.RoundToInt(first.z)),new Vector2Int(Mathf.RoundToInt(end.x),Mathf.RoundToInt(end.z)));
        data=new SerializedObject(arrival);Set(data,"player",player);Set(data,"guard",presentation);Set(data,"notebook",notebook);SetPoints(data,"entrancePath",entrance);SetPoints(data,"escortPath",escort);data.ApplyModifiedPropertiesWithoutUndo();
        var stand=Floor(new Vector2Int(Mathf.RoundToInt(escort.Last().x-1),Mathf.RoundToInt(escort.Last().z)));
        if(!stand.HasValue)throw new Exception("Guard's notebook standing point is blocked");
        data.FindProperty("notebookStandPoint").vector3Value=stand.Value;data.ApplyModifiedPropertiesWithoutUndo();
        foreach(var value in new UnityEngine.Object[]{animator,capsule,presentation,arrival,controller,guard.transform}){EditorUtility.SetDirty(value);if(value is Component c)PrefabUtility.RecordPrefabInstancePropertyModifications(c);}
        EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
        Debug.Log($"CAMPUS_SETUP_OK guardHeight={bounds.size.y:F3}; capsule={capsule.bounds}; entrance={string.Join(";",entrance.Select(p=>p.ToString("F2")))} escort={string.Join(";",escort.Select(p=>p.ToString("F2")))}");
    }
    static void ConfigureSeller(Transform root,UnityEngine.SceneManagement.Scene scene)
    {
        var station=root.GetComponent<ShopStation>();if(!station)station=root.gameObject.AddComponent<ShopStation>();
        foreach(var old in UnityEngine.Object.FindObjectsByType<ShopStation>(FindObjectsInactive.Include,FindObjectsSortMode.None))if(old!=station)UnityEngine.Object.DestroyImmediate(old);
        var data=new SerializedObject(station);var items=data.FindProperty("itemForSale");items.arraySize=3;
        string[] guids={"b0bc9fb64050b0742aa1612027407e38","9281611e63e619f49b1630c63136b254","88d9605c0a51213438b7a7869867e31e"};
        for(int i=0;i<3;i++)items.GetArrayElementAtIndex(i).objectReferenceValue=AssetDatabase.LoadAssetAtPath<BuyableItemDataSO>(AssetDatabase.GUIDToAssetPath(guids[i]));
        Set(data,"_tableTransform",GameObject.Find("SpawnTable")?.transform??scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).Single(t=>t.name=="SpawnTable"));
        data.FindProperty("promptInteractShop").stringValue="Nhấn [E] để mở cửa hàng";data.ApplyModifiedPropertiesWithoutUndo();
        string[] names={"pelvis","spine","chest","head","upper_arm_left","forearm_left","hand_left","upper_arm_right","forearm_right","hand_right","thigh_left","shin.L","foot_left","thigh_right","shin.R","foot_right"};
        Transform[] bones=names.Select(n=>root.GetComponentsInChildren<Transform>(true).Single(t=>t.name==n)).ToArray();
        for(int side=0;side<2;side++)
        {
            int arm=4+side*3;float sign=side==0?-1:1;
            bones[arm].rotation=Quaternion.FromToRotation(bones[arm+1].position-bones[arm].position,root.TransformDirection(new Vector3(sign*.1f,-1,.05f)))*bones[arm].rotation;
            bones[arm+1].rotation=Quaternion.FromToRotation(bones[arm+2].position-bones[arm+1].position,root.TransformDirection(new Vector3(sign*.04f,-1,.1f)))*bones[arm+1].rotation;
        }
        var idle=root.GetComponent<ProceduralCharacterBody>();if(!idle)idle=root.gameObject.AddComponent<ProceduralCharacterBody>();data=new SerializedObject(idle);var list=data.FindProperty("bones");list.arraySize=16;for(int i=0;i<16;i++)list.GetArrayElementAtIndex(i).objectReferenceValue=bones[i];data.ApplyModifiedPropertiesWithoutUndo();
        var bounds=BoundsOf(root);var collider=root.GetComponent<CapsuleCollider>();if(!collider)collider=root.gameObject.AddComponent<CapsuleCollider>();collider.center=root.InverseTransformPoint(bounds.center);collider.height=bounds.size.y/root.lossyScale.y;collider.radius=.48f/root.lossyScale.x;
        foreach(var t in root.GetComponentsInChildren<Transform>(true)){t.gameObject.layer=LayerMask.NameToLayer("Interactable");PrefabUtility.RecordPrefabInstancePropertyModifications(t.gameObject);}
        foreach(var c in root.GetComponentsInChildren<Animator>(true))c.enabled=false;
        foreach(var value in new UnityEngine.Object[]{station,idle,collider}.Concat(bones)){EditorUtility.SetDirty(value);if(value is Component c)PrefabUtility.RecordPrefabInstancePropertyModifications(c);}
        Debug.Log("SELLER_FIX new MaleCharacter: ShopStation, three products, SpawnTable, capsule, Interactable layer and idle assigned");
    }
    static void ConfigureShopUI(UnityEngine.SceneManagement.Scene scene)
    {
        var owner=scene.GetRootGameObjects().Single(g=>g.name=="-------------UI-------------");
        var ui=owner.GetComponent<ShopUIController>();if(!ui)ui=owner.AddComponent<ShopUIController>();
        var data=new SerializedObject(ui);
        string[] names={"shopUI","slotsHolder","btn_close","img_itemIconDetailFrame","txt_itemName","txt_itemDescription","txt_itemPrice","btn_buyButton","balanceText","shopTitleText"};
        long[] ids={368827687,2006733735,2081873975,843526026,463250814,127564037,1248846077,2031845336,1053180528,1116182430};
        for(int i=0;i<names.Length;i++)
        {
            if(!GlobalObjectId.TryParse($"GlobalObjectId_V1-2-{AssetDatabase.AssetPathToGUID(Scene)}-{ids[i]}-0",out var id))throw new Exception("Invalid UI scene reference");
            var value=GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);if(!value)throw new Exception("Missing shop UI reference "+names[i]);Set(data,names[i],value);
        }
        Set(data,"slotUITemplate",AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath("82423259cae81b44396b1ab52c3efd7f")).GetComponent<ShopSlotUI>());
        data.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(ui);
        Debug.Log("SHOP_UI_FIX restored ShopUIController on the persistent UI root; existing buttons, product slots and labels rewired");
    }
    static void CalibrateHand(GameObject guard,GuardPresentation presentation)
    {
        string path="Assets/_Project/Prefabs/Characters/security/guard.fbx";
        var importer=(ModelImporter)AssetImporter.GetAtPath(path);bool readable=importer.isReadable;
        if(!readable){importer.isReadable=true;importer.SaveAndReimport();}
        var skin=guard.GetComponentInChildren<SkinnedMeshRenderer>();var hand=Find(guard.transform,"Hand.R");
        int index=Array.IndexOf(skin.bones,hand);var weights=skin.sharedMesh.boneWeights;var baked=new Mesh();skin.BakeMesh(baked,true);var vertices=baked.vertices;
        var points=new List<Vector3>();
        for(int i=0;i<weights.Length;i++)
        {
            var w=weights[i];float weight=(w.boneIndex0==index?w.weight0:0)+(w.boneIndex1==index?w.weight1:0)+(w.boneIndex2==index?w.weight2:0)+(w.boneIndex3==index?w.weight3:0);
            if(weight>.4f)points.Add(hand.InverseTransformPoint(skin.transform.TransformPoint(vertices[i])));
        }
        if(points.Count<3)throw new Exception("Guard hand skin weights missing");
        Vector3 axis=Vector3.zero;foreach(var p in points.OrderByDescending(p=>p.sqrMagnitude).Take(Mathf.Max(3,points.Count/3)))axis+=p;
        axis.Normalize();var data=new SerializedObject(presentation);data.FindProperty("fingerAxis").vector3Value=axis;data.ApplyModifiedPropertiesWithoutUndo();
        UnityEngine.Object.DestroyImmediate(baked);if(!readable){importer.isReadable=false;importer.SaveAndReimport();}
        Debug.Log($"GUARD_FINGER_AXIS vertices={points.Count} localAxis={axis:F5}");
    }
    static Bounds BoundsOf(Transform root)
    {
        Bounds bounds=default;bool has=false;
        foreach(var renderer in root.GetComponentsInChildren<Renderer>())
        {
            if(renderer is SkinnedMeshRenderer skin){var mesh=new Mesh();skin.BakeMesh(mesh,true);foreach(var v in mesh.vertices){var p=skin.transform.TransformPoint(v);if(!has){bounds=new Bounds(p,Vector3.zero);has=true;}else bounds.Encapsulate(p);}UnityEngine.Object.DestroyImmediate(mesh);}
            else if(!has){bounds=renderer.bounds;has=true;}else bounds.Encapsulate(renderer.bounds);
        }
        return bounds;
    }
    static void AlignNotebook(ShiftNotebook notebook)
    {
        var visual=notebook.GetComponentInChildren<Renderer>();if(!visual)throw new Exception("Notebook visual missing");
        var bounds=visual.bounds;var visualRoot=visual.transform;Vector3 original=visualRoot.position,oldRoot=notebook.transform.position;
        notebook.transform.position=bounds.center;visualRoot.position=original;
        var collider=notebook.GetComponent<BoxCollider>();var local=new Bounds(notebook.transform.InverseTransformPoint(bounds.min),Vector3.zero);
        for(int x=0;x<2;x++)for(int y=0;y<2;y++)for(int z=0;z<2;z++)local.Encapsulate(notebook.transform.InverseTransformPoint(new Vector3(x==0?bounds.min.x:bounds.max.x,y==0?bounds.min.y:bounds.max.y,z==0?bounds.min.z:bounds.max.z)));
        collider.center=local.center;collider.size=Vector3.Max(local.size,Vector3.one*.04f);
        EditorUtility.SetDirty(notebook.transform);EditorUtility.SetDirty(collider);PrefabUtility.RecordPrefabInstancePropertyModifications(visualRoot);
        Debug.Log($"NOTEBOOK_ALIGN interaction={oldRoot:F3} -> {notebook.transform.position:F3}; visual preserved={original:F3}");
    }
    static Transform Find(Transform root,string name)=>root.GetComponentsInChildren<Transform>(true).Single(t=>t.name==name);
    static void Set(SerializedObject obj,string name,UnityEngine.Object value)=>obj.FindProperty(name).objectReferenceValue=value;
    static void SetPoints(SerializedObject obj,string name,Vector3[] points){var p=obj.FindProperty(name);p.arraySize=points.Length;for(int i=0;i<points.Length;i++)p.GetArrayElementAtIndex(i).vector3Value=points[i];}
    static void Transition(AnimatorState a,AnimatorState b,string parameter,AnimatorConditionMode mode,float value)
    {var t=a.AddTransition(b);t.hasExitTime=false;t.duration=.18f;t.AddCondition(mode,value,parameter);}
    static AnimationClip MakeGestureClip(Transform root,AnimationClip idle,string name)
    {
        string path="Assets/_Project/Animations/Guard_"+name+".anim";
        var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(path);if(!clip){clip=new AnimationClip();AssetDatabase.CreateAsset(clip,path);}
        EditorUtility.CopySerialized(idle,clip);clip.name="Guard "+name;
        var settings=AnimationUtility.GetAnimationClipSettings(clip);settings.loopTime=false;AnimationUtility.SetAnimationClipSettings(clip,settings);
        idle.SampleAnimation(root.gameObject,0);var arm=Find(root,"UpperArm.R");var fore=Find(root,"LowerArm.R");
        Quaternion armRest=arm.localRotation,foreRest=fore.localRotation;
        Vector3 direction=root.forward*.9f-root.up*.15f;
        arm.rotation=Quaternion.FromToRotation(fore.position-arm.position,direction)*arm.rotation;
        SetRotation(clip,root,arm,armRest,arm.localRotation);SetRotation(clip,root,fore,foreRest,foreRest*Quaternion.Euler(name=="ShoulderTap"?35:8,0,0));
        idle.SampleAnimation(root.gameObject,0);EditorUtility.SetDirty(clip);return clip;
    }
    static void SetRotation(AnimationClip clip,Transform root,Transform bone,Quaternion from,Quaternion to)
    {
        string path=AnimationUtility.CalculateTransformPath(bone,root);string[] names={"x","y","z","w"};
        for(int i=0;i<4;i++){var curve=new AnimationCurve(new Keyframe(0,from[i]),new Keyframe(.3f,to[i]),new Keyframe(3,to[i]));AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path,typeof(Transform),"m_LocalRotation."+names[i]),curve);}clip.EnsureQuaternionContinuity();
    }
    static Transform[] ignoreRoots;
    static readonly Dictionary<Vector2Int,Vector3?> cells=new();
    static Vector3? Floor(Vector2Int cell)
    {
        if(cells.TryGetValue(cell,out var value))return value;
        var origin=new Vector3(cell.x,.8f,cell.y);
        var hits=Physics.RaycastAll(origin,Vector3.down,3,~0,QueryTriggerInteraction.Ignore).Where(h=>!Ignored(h.collider)&&h.normal.y>.8f&&Mathf.Abs(h.point.y+.064f)<.3f).OrderBy(h=>h.distance).ToArray();
        if(hits.Length==0)return cells[cell]=null;
        var p=hits[0].point;
        bool blocked=Physics.OverlapCapsule(p+Vector3.up*.85f,p+Vector3.up*2.45f,.75f,~0,QueryTriggerInteraction.Ignore).Any(c=>!Ignored(c)&&c.bounds.max.y>p.y+.12f);
        return cells[cell]=blocked?null:p;
    }
    static bool Ignored(Collider c)=>ignoreRoots.Any(t=>c.transform.IsChildOf(t));
    static Vector3[] Route(Vector2Int start,Vector2Int end)
    {
        cells.Clear();var open=new List<Vector2Int>{start};var scores=new Dictionary<Vector2Int,float>{{start,0}};var parent=new Dictionary<Vector2Int,Vector2Int>();var closed=new HashSet<Vector2Int>();
        if(!Floor(start).HasValue||!Floor(end).HasValue)throw new Exception($"Blocked route endpoint {start} -> {end}");
        while(open.Count>0)
        {
            var current=open.OrderBy(p=>scores[p]+Vector2Int.Distance(p,end)).First();open.Remove(current);
            if(current==end){var result=new List<Vector3>{Floor(end).Value};while(parent.TryGetValue(current,out var previous)){current=previous;result.Add(Floor(current).Value);}result.Reverse();return Simplify(result);}
            if(!closed.Add(current))continue;
            for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++)
            {
                if(x==0&&z==0)continue;var next=current+new Vector2Int(x,z);
                if(next.x<35||next.x>86||next.y<25||next.y>52||closed.Contains(next)||!Floor(next).HasValue)continue;
                if(x!=0&&z!=0&&(!Floor(current+new Vector2Int(x,0)).HasValue||!Floor(current+new Vector2Int(0,z)).HasValue))continue;
                float score=scores[current]+(x*z==0?1:1.414214f);if(scores.TryGetValue(next,out var old)&&old<=score)continue;
                scores[next]=score;parent[next]=current;if(!open.Contains(next))open.Add(next);
            }
        }
        throw new Exception($"No collision-free route {start} -> {end}");
    }
    static Vector3[] Simplify(List<Vector3> points)
    {
        var result=new List<Vector3>{points[0]};int index=0;
        while(index<points.Count-1)
        {
            int next=points.Count-1;
            for(;next>index+1;next--){Vector3 delta=points[next]-points[index];var hits=Physics.CapsuleCastAll(points[index]+Vector3.up*.85f,points[index]+Vector3.up*2.45f,.75f,delta.normalized,delta.magnitude,~0,QueryTriggerInteraction.Ignore);if(!hits.Any(h=>!Ignored(h.collider)))break;}
            result.Add(points[next]);index=next;
        }
        return result.ToArray();
    }
}
