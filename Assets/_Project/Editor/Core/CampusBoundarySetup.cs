using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

public static class CampusBoundarySetup
{
    const string Scene="Assets/Scenes/MainScene.unity";
    public const string RootName="Campus Invisible Boundaries";
    struct Edge { public bool vertical;public float coordinate,start,end;public Vector3 outward; }
    public static void Apply()
    {
        var scene=EditorSceneManager.OpenScene(Scene);
        var campus=UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsSortMode.None).Single(t=>t.name=="IUH_Campus_Ground_PSX_v2_Dark");
        var old=GameObject.Find(RootName);if(old)UnityEngine.Object.DestroyImmediate(old);
        var root=new GameObject(RootName).transform;
        var perimeter=new GameObject("Outer Perimeter").transform;perimeter.SetParent(root,false);
        var parkingGroup=new GameObject("Parking Closed").transform;parkingGroup.SetParent(root,false);
        var alleyGroup=new GameObject("Side Alley Closed").transform;alleyGroup.SetParent(root,false);
        var ground=campus.Find("IUH_Campus_Ground").GetComponent<Renderer>().bounds;
        var road=campus.Find("IUH_Road_Ground").GetComponent<Renderer>().bounds;
        var shop=campus.Find("Shop").Find("shopping_stall");
        var shopFloor=shop.GetComponentsInChildren<Collider>(true).Single(c=>c.name=="Cube (8)").bounds;
        var annexFloor=campus.Find("PSV2_Root.001").GetComponentsInChildren<Renderer>(true).Single(r=>r.name.StartsWith("PSV2_GroundFloor")).bounds;
        var rectangles=new[]{Footprint(ground),Footprint(road),Footprint(shopFloor),Footprint(annexFloor)};
        int number=0;
        foreach(var edge in Exterior(rectangles))
        {
            Vector3 center=edge.vertical?new Vector3(edge.coordinate,2,(edge.start+edge.end)*.5f):new Vector3((edge.start+edge.end)*.5f,2,edge.coordinate);
            center-=edge.outward*.35f;
            string direction=edge.outward.x>0?"East":edge.outward.x<0?"West":edge.outward.z>0?"North":"South";
            Vector3 size=edge.vertical?new Vector3(.7f,20,edge.end-edge.start+.7f):new Vector3(edge.end-edge.start+.7f,20,.7f);
            Box(perimeter,$"Outer {++number:00} {direction}",center,size);
        }
        var parking=campus.Find("Parking");var renderers=parking.GetComponentsInChildren<Renderer>();
        Block(parkingGroup,"Parking Interior",renderers.Single(r=>r.name.StartsWith("G_Single_NotchedSlab")).bounds,.25f);
        Block(parkingGroup,"Parking Basement Ramp",renderers.Single(r=>r.name.StartsWith("B1_EntranceApron")).bounds,.3f);
        Block(parkingGroup,"Parking Front Stairs",Combined(renderers.Where(r=>r.name.StartsWith("Front_"))),.3f);
        Block(parkingGroup,"Parking Rear West Stairs",Combined(renderers.Where(r=>r.name.StartsWith("Rear_R_"))),.3f);
        Block(parkingGroup,"Parking Rear East Stairs",Combined(renderers.Where(r=>r.name.StartsWith("Rear_L_"))),.3f);
        var building=Combined(campus.Find("FCG_Building.001").GetComponentsInChildren<Renderer>());
        var fence=campus.Find("fence").GetComponent<Renderer>().bounds;
        float minX=building.min.x-.3f,maxX=building.max.x+.3f,minZ=building.max.z-.5f,maxZ=fence.max.z+.3f;
        Box(alleyGroup,"Alley Between FCG And Fence",new Vector3((minX+maxX)*.5f,2,(minZ+maxZ)*.5f),new Vector3(maxX-minX,20,maxZ-minZ));
        root.gameObject.isStatic=true;Physics.SyncTransforms();
        foreach(var cutscene in UnityEngine.Object.FindObjectsByType<NightShiftJanitor.Gameplay.CampusArrivalCutscene>(FindObjectsSortMode.None))
            foreach(var p in cutscene.EntrancePath.Concat(cutscene.EscortPath))
                if(root.GetComponentsInChildren<BoxCollider>().Any(c=>c.bounds.Contains(p+Vector3.up*1.5f)))throw new Exception("Boundary overlaps arrival route: "+p);
        EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
        Debug.Log($"BOUNDARY_SETUP_OK perimeter={number} parking=5 alley=1; total={root.GetComponentsInChildren<BoxCollider>().Length}; all static colliders without renderers; vertical range -8..12");
        foreach(var c in root.GetComponentsInChildren<BoxCollider>())Debug.Log($"BOUNDARY {c.name} min={c.bounds.min:F2} max={c.bounds.max:F2}");
    }
    static Rect Footprint(Bounds bounds)=>Rect.MinMaxRect(Round(bounds.min.x),Round(bounds.min.z),Round(bounds.max.x),Round(bounds.max.z));
    static float Round(float value)=>Mathf.Round(value*100)*.01f;
    static Bounds Combined(IEnumerable<Renderer> renderers)
    {var array=renderers.ToArray();if(array.Length==0)throw new Exception("Expected boundary reference meshes");var b=array[0].bounds;foreach(var r in array)b.Encapsulate(r.bounds);return b;}
    static void Box(Transform parent,string name,Vector3 center,Vector3 size)
    {var go=new GameObject(name);go.transform.SetParent(parent,false);go.transform.position=center;go.isStatic=true;var box=go.AddComponent<BoxCollider>();box.size=size;box.isTrigger=false;}
    static void Block(Transform parent,string name,Bounds bounds,float padding)
    {Box(parent,name,new Vector3(bounds.center.x,2,bounds.center.z),new Vector3(bounds.size.x+padding*2,20,bounds.size.z+padding*2));}
    static Edge[] Exterior(Rect[] rectangles)
    {
        var xs=rectangles.SelectMany(r=>new[]{r.xMin,r.xMax}).Distinct().OrderBy(x=>x).ToArray();
        var zs=rectangles.SelectMany(r=>new[]{r.yMin,r.yMax}).Distinct().OrderBy(x=>x).ToArray();
        var fill=new bool[xs.Length-1,zs.Length-1];
        for(int x=0;x<xs.Length-1;x++)for(int z=0;z<zs.Length-1;z++)fill[x,z]=rectangles.Any(r=>r.Contains(new Vector2((xs[x]+xs[x+1])*.5f,(zs[z]+zs[z+1])*.5f)));
        var edges=new List<Edge>();
        for(int x=0;x<xs.Length-1;x++)for(int z=0;z<zs.Length-1;z++)if(fill[x,z])
        {
            if(x==0||!fill[x-1,z])edges.Add(new Edge{vertical=true,coordinate=xs[x],start=zs[z],end=zs[z+1],outward=Vector3.left});
            if(x==xs.Length-2||!fill[x+1,z])edges.Add(new Edge{vertical=true,coordinate=xs[x+1],start=zs[z],end=zs[z+1],outward=Vector3.right});
            if(z==0||!fill[x,z-1])edges.Add(new Edge{coordinate=zs[z],start=xs[x],end=xs[x+1],outward=Vector3.back});
            if(z==zs.Length-2||!fill[x,z+1])edges.Add(new Edge{coordinate=zs[z+1],start=xs[x],end=xs[x+1],outward=Vector3.forward});
        }
        var merged=new List<Edge>();
        foreach(var group in edges.GroupBy(e=>new{e.vertical,e.coordinate,e.outward}))
        {
            Edge current=default;bool has=false;
            foreach(var edge in group.OrderBy(e=>e.start))
            {if(has&&Mathf.Abs(current.end-edge.start)<.02f)current.end=edge.end;else{if(has)merged.Add(current);current=edge;has=true;}}
            if(has)merged.Add(current);
        }
        return merged.ToArray();
    }
    public static void InspectShopFloor()
    {
        EditorSceneManager.OpenScene(Scene);
        var shop=UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsSortMode.None).Single(t=>t.name=="shopping_stall");
        foreach(var c in shop.GetComponentsInChildren<Collider>(true))Debug.Log($"SHOP_COLLIDER {c.name} min={c.bounds.min:F2} max={c.bounds.max:F2}");
        for(int x=70;x<=84;x+=2)for(int z=60;z<=72;z+=2)
        {
            var hits=Physics.RaycastAll(new Vector3(x,.5f,z),Vector3.down,3,~0,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance).ToArray();
            Debug.Log($"SHOP_FLOOR x={x} z={z} hit={(hits.Length>0?hits[0].collider.name:"NONE")} y={(hits.Length>0?hits[0].point.y:-999):F2}");
        }
        var camera=new GameObject("Temporary alley identification").AddComponent<Camera>();camera.transform.position=new Vector3(-39,2.7f,35);camera.transform.LookAt(new Vector3(-65,2.7f,35));camera.farClipPlane=180;
        Capture(camera,"NSJ_AlleyIdentification_v1.png");
    }
    static void Capture(Camera camera,string file)
    {
        var rt=new RenderTexture(1280,720,24);rt.Create();UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest{destination=rt});
        var previous=RenderTexture.active;RenderTexture.active=rt;var image=new Texture2D(1280,720,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1280,720),0,0);image.Apply();System.IO.File.WriteAllBytes(System.IO.Path.Combine(System.IO.Path.GetTempPath(),file),image.EncodeToPNG());RenderTexture.active=previous;
    }
    public static void Inspect()
    {
        EditorSceneManager.OpenScene(Scene);
        var roots=UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include,FindObjectsSortMode.None);
        var campus=roots.Single(t=>t.name=="IUH_Campus_Ground_PSX_v2_Dark");
        foreach(var t in roots.Where(t=>t.parent==campus||t.name=="IUH_Campus_Ground"||t.name=="IUH_Road_Ground"||t.name=="Parking"||t.name=="fence"))
        {
            var renderers=t.GetComponentsInChildren<Renderer>(true);if(renderers.Length==0)continue;
            var b=renderers[0].bounds;foreach(var r in renderers)b.Encapsulate(r.bounds);
            Debug.Log($"CAMPUS_PART {t.name} pos={t.position:F2} boundsMin={b.min:F2} max={b.max:F2} meshes={renderers.Length} colliders={t.GetComponentsInChildren<Collider>(true).Length}");
        }
        foreach(var t in roots.Where(t=>t.name=="Parking"||t.name=="IUH_Campus_Ground"||t.name=="IUH_Road_Ground"))
            foreach(var r in t.GetComponentsInChildren<Renderer>(true))Debug.Log($"GROUND_PART {r.name} min={r.bounds.min:F2} max={r.bounds.max:F2} collider={r.GetComponent<Collider>()}");
        var camera=new GameObject("Temporary campus overview").AddComponent<Camera>();camera.orthographic=true;camera.orthographicSize=115;
        camera.transform.SetPositionAndRotation(new Vector3(27,220,-55),Quaternion.Euler(90,0,0));camera.farClipPlane=400;camera.cullingMask=~0;
        var rt=new RenderTexture(1280,1024,24);rt.Create();UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest{destination=rt});
        var previous=RenderTexture.active;RenderTexture.active=rt;var image=new Texture2D(1280,1024,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1280,1024),0,0);image.Apply();System.IO.File.WriteAllBytes(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NSJ_CampusBoundary_Overview_v1.png"),image.EncodeToPNG());RenderTexture.active=previous;
    }
}
