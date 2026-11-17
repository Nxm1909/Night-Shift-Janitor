using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
public static class ValidateSnatcherClips
{
 public static object Main()
 {
  if(EditorApplication.isPlaying) throw new Exception("Run outside Play mode");
  const string dir="Assets/_Project/Models/Snatcher/";
  AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
  var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(dir+"Snatcher_WeepingAngel.fbx");
  var go=UnityEngine.Object.Instantiate(prefab);
  go.hideFlags=HideFlags.HideAndDontSave;
  var rows=new List<object>();
  try {
   foreach(var guid in AssetDatabase.FindAssets("t:AnimationClip",new[]{dir})) {
    var path=AssetDatabase.GUIDToAssetPath(guid);
    if(!path.EndsWith(".anim")) continue;
    var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
    var bindings=AnimationUtility.GetCurveBindings(clip);
    var missing=bindings.Where(b=>b.type==typeof(Transform) && b.path.Length>0 && go.transform.Find(b.path)==null).Select(b=>b.path).Distinct().ToArray();
    if(missing.Length>0) throw new Exception(clip.name+" missing paths: "+string.Join(",",missing));
    if(bindings.Length==0) throw new Exception(clip.name+" has NO imported curves");
    var bones=go.GetComponentsInChildren<Transform>(true);
    var head=bones.First(b=>b.name.EndsWith("Head"));
    clip.SampleAnimation(go,0);
    var start=bones.Select(b=>b.localRotation).ToArray();
    Vector3 first=head.position;
    float movement=0;
    for(int i=0;i<=60;i++) {
     clip.SampleAnimation(go,clip.length*i/60f);
     foreach(var b in bones) if(float.IsNaN(b.position.x)||float.IsInfinity(b.position.y)) throw new Exception("Non-finite bone in "+clip.name);
     movement=Mathf.Max(movement,Vector3.Distance(first,head.position));
    }
    float seam=0;
    if(clip.isLooping) for(int i=0;i<bones.Length;i++) seam=Mathf.Max(seam,Quaternion.Angle(start[i],bones[i].localRotation));
    if(clip.isLooping && seam>0.1f) throw new Exception("Loop seam "+seam);
    if(clip.name.Contains("Hunt") && movement<0.005f) throw new Exception("Run clip does not move the skeleton");
    rows.Add(new { clip=clip.name, seconds=clip.length, curves=bindings.Length, headTravel=movement, loopSeamDegrees=seam });
   }
  } finally { UnityEngine.Object.DestroyImmediate(go); }
  if(rows.Count!=9) throw new Exception("Expected 9 clips, got "+rows.Count);
  var brain=UnityEngine.Object.FindObjectsByType<WeepingAngelController>(FindObjectsInactive.Include,FindObjectsSortMode.None).FirstOrDefault();
  return string.Join("\n",rows) + "\nScene: " + (brain==null ? "none" : $"catch={brain.catchDistance}, stand={brain.killStandDistance}, blackout={brain.blackoutDelay}, scale={brain.animator.transform.lossyScale.x}");
 }
}
