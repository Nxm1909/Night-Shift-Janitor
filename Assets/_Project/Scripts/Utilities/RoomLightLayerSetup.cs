#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object=UnityEngine.Object;

namespace NightShiftJanitor.EditorTools
{
    /// <summary>Reversible lighting isolation. Imported meshes and colliders remain untouched.</summary>
    public static class RoomLightLayerSetup
    {
        const string Journal="LightingLayerChanges.tsv";
        const string Archive="Assets/_Project/Models/Room Lighting Meshes.asset";
        static readonly string[] Names={"Bottom_A","Bottom_B","Computer","East_Lower","East_Middle","East_Upper","Laboratory","Middle_A","North_A","North_B","South_A","South_B","Restroom"};
        static string Id(Object o)=>o?GlobalObjectId.GetGlobalObjectIdSlow(o).ToString():"";
        static Object Resolve(string id)=>GlobalObjectId.TryParse(id,out var key)?GlobalObjectId.GlobalObjectIdentifierToObjectSlow(key):null;
        static void Log(params object[] fields)=>File.AppendAllText(Journal,string.Join("\t",fields)+"\n");
        static string Path(Transform t)=>t.parent?Path(t.parent)+"/"+t.name:t.name;
        static void NameLayer(int index,string name)
        {
            var tag=new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers=tag.FindProperty("m_RenderingLayers");while(layers.arraySize<=index){layers.InsertArrayElementAtIndex(layers.arraySize);layers.GetArrayElementAtIndex(layers.arraySize-1).stringValue="";}
            Log("Layer",index,layers.GetArrayElementAtIndex(index).stringValue,name);
            layers.GetArrayElementAtIndex(index).stringValue=name;tag.ApplyModifiedProperties();
        }
        static RoomLightingRegions.Region[] Regions(Transform building)
        {
            var bounce=Object.FindFirstObjectByType<CeilingBounceLighting>();
            var ceilings=new SerializedObject(bounce).FindProperty("classroomCeilings");
            var bounds=Enumerable.Range(0,ceilings.arraySize).Select(i=>(BoxCollider)ceilings.GetArrayElementAtIndex(i).objectReferenceValue).Where(c=>c).Select(c=>c.bounds).ToList();
            var result=new List<RoomLightingRegions.Region>();
            foreach(string name in Names)
            {
                var group=building.Find("Classroom Gameplay/"+(name=="Restroom"?"Restroom Lighting/Restroom Lights":name+"/LEDs"));
                if(!group)throw new Exception("Missing room lights: "+name);
                var lights=group.GetComponentsInChildren<Light>(true);Vector3 center=Vector3.zero;foreach(var l in lights)center+=l.transform.position;center/=lights.Length;
                Bounds roof;
                if(name=="Restroom")roof=new Bounds(new Vector3(-618.2f,9.38f,-254.3f),new Vector3(16f,.16f,19f));
                else roof=bounds.OrderBy(b=>Vector2.Distance(new Vector2(b.center.x,b.center.z),new Vector2(center.x,center.z))).First();
                var room=new Bounds(new Vector3(roof.center.x,6.87f,roof.center.z),new Vector3(roof.size.x,5.1f,roof.size.z));
                result.Add(new RoomLightingRegions.Region{name=name,bounds=room,mask=1u<<(8+Array.IndexOf(Names,name))});
            }
            return result.ToArray();
        }
        [MenuItem("Tools/Night Shift Janitor/Lighting/1 - Trial Bottom B")]
        public static void Trial()=>Apply(true);
        [MenuItem("Tools/Night Shift Janitor/Lighting/2 - Apply All Rooms")]
        public static void ApplyAll()=>Apply(false);
        public static string Apply(bool trial)
        {
            if(EditorApplication.isPlaying)throw new Exception("Exit Play Mode first.");
            if(File.Exists(Journal))throw new Exception("An existing setup journal exists. Restore it before applying again.");
            var building=GameObject.Find("tenth_floor_psx_textured_v5").transform;
            var all=Regions(building);var regions=trial?all.Where(z=>z.name=="Bottom_B").ToArray():all;
            File.WriteAllText(Journal,"# Reversible rendering-layer changes. Light intensity/color/range/shadows are recorded and preserved.\n");
            Log("LayerCount",new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]).FindProperty("m_RenderingLayers").arraySize);
            NameLayer(1,"Hallway");foreach(var zone in regions)NameLayer(Array.IndexOf(Names,zone.name)+8,"Room_"+zone.name);
            var bounceLighting=Object.FindFirstObjectByType<CeilingBounceLighting>();
            if(!trial&&bounceLighting&&bounceLighting.enabled)NameLayer(4,"Hallway Ceiling Bounce");
            foreach(var guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset"))
            {
                var rp=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid));var so=new SerializedObject(rp);
                var support=so.FindProperty("m_SupportsLightLayers");Log("Setting",Id(rp),support.propertyPath,support.boolValue,true);support.boolValue=true;
                if(rp.name.IndexOf("Mobile",StringComparison.OrdinalIgnoreCase)>=0){var shadow=so.FindProperty("m_AdditionalLightShadowsSupported");Log("Setting",Id(rp),shadow.propertyPath,shadow.boolValue,false);shadow.boolValue=false;}
                so.ApplyModifiedProperties();
            }
            int lightsChanged=0,renderersChanged=0,split=0;
            foreach(var light in building.GetComponentsInChildren<Light>(true))
            {
                string path=Path(light.transform);uint target=0;
                foreach(var zone in regions)if(path.Contains("Classroom Gameplay/"+(zone.name=="Restroom"?"Restroom Lighting/Restroom Lights/":zone.name+"/"))){target=zone.mask;break;}
                if(!trial&&target==0)target=2u;
                if(target==0)continue;
                var data=light.GetUniversalAdditionalLightData();Log("Light",Id(light),(uint)data.renderingLayers,target,light.range,light.range,light.intensity,light.color.r,light.color.g,light.color.b,light.shadows,path);
                Undo.RecordObject(data,"Isolate light region");data.renderingLayers=target;EditorUtility.SetDirty(data);lightsChanged++;
            }
            foreach(var surface in building.GetComponentsInChildren<MeshRenderer>(true).ToArray())
            {
                if(!surface.TryGetComponent<MeshFilter>(out var filter)||!filter.sharedMesh)continue;
                var hit=regions.Where(z=>{var candidate=z.bounds;candidate.Expand(1.4f);return candidate.Intersects(surface.bounds);}).ToArray();
                uint old=surface.renderingLayerMask;
                string label=surface.name.ToLowerInvariant();var size=surface.bounds.size;
                bool needsSplit=surface.bounds.max.y>=4.2f&&(size.x>5f||size.z>5f||
                    size.y>2f&&Mathf.Max(size.x,size.z)>1.2f&&(label.Contains("glass")||label.Contains("door_leaf")));
                if(hit.Length>0&&!needsSplit)
                {
                    var centerZone=regions.FirstOrDefault(z=>z.bounds.Contains(surface.bounds.center));
                    uint target=centerZone.mask!=0?centerZone.mask:2u;
                    Log("Renderer",Id(surface),old,Id(filter.sharedMesh),Path(surface.transform));
                    Undo.RecordObject(surface,"Prioritize local lighting for small props");surface.renderingLayerMask=old|target;renderersChanged++;continue;
                }
                if(hit.Length==0){if(!trial){Log("Renderer",Id(surface),old,Id(filter.sharedMesh));Undo.RecordObject(surface,"Hallway rendering layer");surface.renderingLayerMask=old|2u;renderersChanged++;}continue;}
                // Small objects wholly inside one room need no new mesh or draw call.
                var whole=hit.FirstOrDefault(z=>z.bounds.Contains(surface.bounds.min)&&z.bounds.Contains(surface.bounds.max));
                if(whole.mask!=0){Log("Renderer",Id(surface),old,Id(filter.sharedMesh));Undo.RecordObject(surface,"Room rendering layer");surface.renderingLayerMask=old|whole.mask;renderersChanged++;continue;}
                var groups=Split(filter.sharedMesh,surface.transform,hit);
                if(groups.Count==1){uint mask=groups.Keys.First();Log("Renderer",Id(surface),old,Id(filter.sharedMesh));Undo.RecordObject(surface,"Room rendering layer");surface.renderingLayerMask=old|mask;renderersChanged++;continue;}
                if(groups.Count==0)continue;
                Log("Renderer",Id(surface),old,Id(filter.sharedMesh));Undo.RecordObject(filter,"Split lighting surface");Undo.RecordObject(surface,"Split lighting surface");
                bool first=true;
                foreach(var group in groups)
                {
                    var mesh=group.Value.Build(surface.name+" Layer "+group.Key);Store(mesh);
                    if(first){filter.sharedMesh=mesh;surface.renderingLayerMask=old|group.Key;first=false;}
                    else
                    {
                        var part=new GameObject("Lighting Region "+group.Key);Undo.RegisterCreatedObjectUndo(part,"Split shared lighting mesh");part.transform.SetParent(surface.transform,false);part.layer=surface.gameObject.layer;
                        var mf=part.AddComponent<MeshFilter>();mf.sharedMesh=mesh;var mr=part.AddComponent<MeshRenderer>();
                        mr.sharedMaterials=surface.sharedMaterials;mr.shadowCastingMode=surface.shadowCastingMode;mr.receiveShadows=surface.receiveShadows;mr.lightProbeUsage=surface.lightProbeUsage;mr.reflectionProbeUsage=surface.reflectionProbeUsage;mr.probeAnchor=surface.probeAnchor;mr.lightmapIndex=surface.lightmapIndex;mr.lightmapScaleOffset=surface.lightmapScaleOffset;mr.enabled=surface.enabled;mr.renderingLayerMask=old|group.Key;
                        GameObjectUtility.SetStaticEditorFlags(part,GameObjectUtility.GetStaticEditorFlags(surface.gameObject));
                        Log("Child",Id(surface.transform),part.name);
                    }
                }
                split++;renderersChanged++;
            }
            if(!trial)
            {
                var map=building.GetComponent<RoomLightingRegions>();if(!map){map=Undo.AddComponent<RoomLightingRegions>(building.gameObject);EditorSceneManager.SaveOpenScenes();Log("CreatedComponent",Id(map));}
                var so=new SerializedObject(map);var list=so.FindProperty("regions");list.arraySize=all.Length;
                for(int i=0;i<all.Length;i++){var item=list.GetArrayElementAtIndex(i);item.FindPropertyRelative("name").stringValue=all[i].name;item.FindPropertyRelative("bounds").boundsValue=all[i].bounds;item.FindPropertyRelative("mask").uintValue=all[i].mask;}so.ApplyModifiedProperties();
            }
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(building.gameObject.scene);EditorSceneManager.SaveOpenScenes();
            return $"{regions.Length} room(s), {lightsChanged} lights, {renderersChanged} renderers, {split} shared meshes split. No range/color/intensity edits.";
        }
        static void Store(Mesh mesh){if(!File.Exists(Archive))AssetDatabase.CreateAsset(mesh,Archive);else AssetDatabase.AddObjectToAsset(mesh,Archive);}
        [MenuItem("Tools/Night Shift Janitor/Lighting/Restore Before Layer Setup")]
        public static void Restore()
        {
            if(EditorApplication.isPlaying)throw new Exception("Exit Play Mode first.");if(!File.Exists(Journal))return;
            foreach(string line in File.ReadAllLines(Journal).Reverse())
            {
                var x=line.Split('\t');if(x.Length<2||x[0].StartsWith("#"))continue;
                if(x[0]=="Created"||x[0]=="CreatedComponent"){var o=Resolve(x[1]);if(o)Undo.DestroyObjectImmediate(o);}
                if(x[0]=="Child"&&Resolve(x[1]) is Transform parent){var part=parent.Find(x[2]);if(part)Undo.DestroyObjectImmediate(part.gameObject);}
                if(x[0]=="Renderer"&&Resolve(x[1]) is MeshRenderer r){Undo.RecordObject(r,"Restore original light layers");r.renderingLayerMask=uint.Parse(x[2]);if(r.TryGetComponent<MeshFilter>(out var f)){Undo.RecordObject(f,"Restore original mesh");f.sharedMesh=(Mesh)Resolve(x[3]);}}
                if(x[0]=="Light"&&Resolve(x[1]) is Light l){l.GetUniversalAdditionalLightData().renderingLayers=uint.Parse(x[2]);EditorUtility.SetDirty(l.GetUniversalAdditionalLightData());}
                if(x[0]=="Setting"&&Resolve(x[1]) is Object setting){var so=new SerializedObject(setting);so.FindProperty(x[2]).boolValue=bool.Parse(x[3]);so.ApplyModifiedProperties();}
                if(x[0]=="Layer"){var tag=new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);tag.FindProperty("m_RenderingLayers").GetArrayElementAtIndex(int.Parse(x[1])).stringValue=x[2];tag.ApplyModifiedProperties();}
                if(x[0]=="LayerCount"){var tag=new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);tag.FindProperty("m_RenderingLayers").arraySize=int.Parse(x[1]);tag.ApplyModifiedProperties();}
            }
            File.Copy(Journal,Journal+".restored",true);File.Delete(Journal);AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());EditorSceneManager.SaveOpenScenes();
        }
        struct Vertex
        {
            public Vector3 p,n;public Vector4 tangent;public Vector2 uv,uv2;public Color color;
            public static Vertex Lerp(Vertex a,Vertex b,float t)=>new Vertex{p=Vector3.LerpUnclamped(a.p,b.p,t),n=Vector3.LerpUnclamped(a.n,b.n,t),tangent=Vector4.LerpUnclamped(a.tangent,b.tangent,t),uv=Vector2.LerpUnclamped(a.uv,b.uv,t),uv2=Vector2.LerpUnclamped(a.uv2,b.uv2,t),color=Color.LerpUnclamped(a.color,b.color,t)};
        }
        sealed class Builder
        {
            public readonly List<Vertex> vertices=new();public readonly List<int>[] triangles;
            public Builder(int count){triangles=Enumerable.Range(0,count).Select(_=>new List<int>()).ToArray();}
            public void Add(List<Vertex> polygon,int submesh)
            {
                if(polygon.Count<3)return;int start=vertices.Count;vertices.AddRange(polygon);
                for(int i=1;i<polygon.Count-1;i++){if(Vector3.Cross(polygon[i].p-polygon[0].p,polygon[i+1].p-polygon[0].p).sqrMagnitude<1e-14f)continue;triangles[submesh].AddRange(new[]{start,start+i,start+i+1});}
            }
            public Mesh Build(string name){var m=new Mesh{name=name,indexFormat=vertices.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};m.SetVertices(vertices.Select(v=>v.p).ToList());m.SetNormals(vertices.Select(v=>v.n).ToList());m.SetTangents(vertices.Select(v=>v.tangent).ToList());m.SetUVs(0,vertices.Select(v=>v.uv).ToList());m.SetUVs(1,vertices.Select(v=>v.uv2).ToList());m.SetColors(vertices.Select(v=>v.color).ToList());m.subMeshCount=triangles.Length;for(int i=0;i<triangles.Length;i++)m.SetTriangles(triangles[i],i);m.RecalculateBounds();return m;}
        }
        static Dictionary<uint,Builder> Split(Mesh mesh,Transform transform,RoomLightingRegions.Region[] zones)
        {
            var groups=new Dictionary<uint,Builder>();var p=mesh.vertices;var n=mesh.normals;var t=mesh.tangents;var uv=mesh.uv;var uv2=mesh.uv2;var colors=mesh.colors;
            Vertex V(int i)=>new Vertex{p=p[i],n=n.Length==p.Length?n[i]:Vector3.up,tangent=t.Length==p.Length?t[i]:new Vector4(1,0,0,1),uv=uv.Length==p.Length?uv[i]:Vector2.zero,uv2=uv2.Length==p.Length?uv2[i]:Vector2.zero,color=colors.Length==p.Length?colors[i]:Color.white};
            void Add(uint mask,List<Vertex> poly,int sub){if(poly.Count<3)return;if(!groups.TryGetValue(mask,out var builder))groups[mask]=builder=new Builder(mesh.subMeshCount);builder.Add(poly,sub);}
            for(int sub=0;sub<mesh.subMeshCount;sub++)
            {
                var indices=mesh.GetTriangles(sub);
                for(int i=0;i<indices.Length;i+=3)
                {
                    var remaining=new List<List<Vertex>>{new(){V(indices[i]),V(indices[i+1]),V(indices[i+2])}};
                    foreach(var zone in zones)
                    {
                        var outside=new List<List<Vertex>>();
                        foreach(var polygon in remaining)
                        {
                            var inside=polygon;
                            for(int axis=0;axis<3&&inside.Count>=3;axis++)for(int side=0;side<2&&inside.Count>=3;side++)
                            {
                                int a=axis;float bound=side==0?zone.bounds.min[axis]:zone.bounds.max[axis];float sign=side==0?1f:-1f;
                                // Classify the visible side of shared walls. Roof bounds
                                // end at the wall center, not at the plaster's inner face.
                                Vector3 FacePoint(Vertex v)=>transform.TransformPoint(v.p)+transform.localToWorldMatrix.inverse.transpose.MultiplyVector(v.n).normalized*.65f;
                                float Distance(Vertex v)=>(FacePoint(v)[a]-bound)*sign;
                                var rejected=Clip(inside,Distance,false);if(rejected.Count>=3)outside.Add(rejected);inside=Clip(inside,Distance,true);
                            }
                            Add(zone.mask,inside,sub);
                        }
                        remaining=outside;
                    }
                    foreach(var polygon in remaining)Add(2u,polygon,sub);
                }
            }
            foreach(var key in groups.Keys.ToArray())if(groups[key].triangles.All(l=>l.Count==0))groups.Remove(key);
            return groups;
        }
        static List<Vertex> Clip(List<Vertex> input,Func<Vertex,float> distance,bool keepInside)
        {
            var output=new List<Vertex>();if(input.Count==0)return output;
            Vertex before=input[input.Count-1];float previous=distance(before);bool wasIn=keepInside?previous>=0:previous<0;
            foreach(var current in input){float d=distance(current);bool isIn=keepInside?d>=0:d<0;if(isIn!=wasIn)output.Add(Vertex.Lerp(before,current,previous/(previous-d)));if(isIn)output.Add(current);before=current;previous=d;wasIn=isIn;}
            return output;
        }
    }
}

#endif
