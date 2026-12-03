using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Save;
using NightShiftJanitor.UI;

public sealed class CampusArrivalTests
{
    const string SaveKey="NSJ.CampusArrivalTests";
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)] static void ProtectSaves()
    {if(SessionState.GetBool(SaveKey,false))SaveManager.SetSaveService(new MemorySaves());}
    sealed class MemorySaves:ISaveService
    {
        readonly Dictionary<string,string> data=new();
        public void Save(string id,string json)=>data[id]=json;public string Load(string id)=>data.TryGetValue(id,out var text)?text:null;
        public string[] ListSaveIds()=>data.Keys.ToArray();public bool Exists(string id)=>data.ContainsKey(id);public long GetLastWriteTimeUtcTicks(string id)=>DateTime.UtcNow.Ticks;public void Delete(string id)=>data.Remove(id);
    }
    [Test] public void ArrivalOnlyRunsForFreshDayOne()
    {
        var data=new PlayerSaveData();Assert.That(CampusArrivalCutscene.ShouldPlay(data),Is.True);
        data.gameplay.hasResumeState=true;Assert.That(CampusArrivalCutscene.ShouldPlay(data),Is.False);
        data.gameplay.hasResumeState=false;data.run.campusArrivalSeen=true;Assert.That(CampusArrivalCutscene.ShouldPlay(data),Is.False);
        data.run.campusArrivalSeen=false;data.run.currentDay=2;Assert.That(CampusArrivalCutscene.ShouldPlay(data),Is.True);
        data.run.campusArrivalDay=2;Assert.That(CampusArrivalCutscene.ShouldPlay(data),Is.False);
        Assert.That(CampusArrivalCutscene.ShouldPlay(null),Is.False);
    }
    [Test] public void SceneHasNonEmissiveBenchesShopAndGuardAnimations()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var material=AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Prefabs/Environment/bench/GasStationPSX.mat");
        Assert.That(material.IsKeywordEnabled("_EMISSION"),Is.False);Assert.That(material.GetColor("_EmissionColor").maxColorComponent,Is.Zero);
        var guard=UnityEngine.Object.FindFirstObjectByType<GuardPresentation>();Assert.That(guard,Is.Not.Null);
        Assert.That(guard.Animator.runtimeAnimatorController.animationClips.Select(c=>c.name).Distinct().Count(),Is.EqualTo(4));
        var capsule=guard.GetComponent<CharacterController>();Assert.That(capsule.bounds.size.y,Is.InRange(2.8f,3.4f));Assert.That(capsule.bounds.size.x,Is.InRange(.7f,.9f));
        var shop=UnityEngine.Object.FindObjectsByType<ShopStation>(FindObjectsSortMode.None);Assert.That(shop.Length,Is.EqualTo(1));Assert.That(shop[0].name,Is.EqualTo("MaleCharacter"));Assert.That(shop[0].ItemForSale.Length,Is.EqualTo(3));
        Assert.That(shop[0].GetComponent<Collider>(),Is.Not.Null);Assert.That(shop[0].gameObject.layer,Is.EqualTo(LayerMask.NameToLayer("Interactable")));
        Assert.That(UnityEngine.Object.FindFirstObjectByType<CampusArrivalCutscene>().CanBegin,Is.True);
    }
    [UnityTest] public IEnumerator ArrivalReachesNotebookWithGuardAndReleasesControls()
    {
        SessionState.SetBool(SaveKey,true);EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");yield return new EnterPlayMode();yield return null;
        try
        {
            var bootstrap=UnityEngine.Object.FindFirstObjectByType<DayBootstrapper>();
            typeof(DayBootstrapper).GetMethod("EnterGameplay",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bootstrap,new object[]{false});
            var arrival=UnityEngine.Object.FindFirstObjectByType<CampusArrivalCutscene>();if(!arrival.IsPlaying)arrival.Begin();
            var player=UnityEngine.Object.FindFirstObjectByType<PlayerController>();Assert.That(player.HasScriptedControls,Is.True);
            Assert.That(PlayerDialogueUI.IsInteractionActive,Is.True);
            Assert.That(UnityEngine.Object.FindFirstObjectByType<NightShiftJanitor.UI.HotbarUI>().GetComponent<CanvasGroup>().alpha,Is.Zero);
            Assert.That(bootstrap.CanSaveCurrent(out var reason),Is.False);StringAssert.Contains("arrival",reason);
            Time.timeScale=3;
            var guard=UnityEngine.Object.FindFirstObjectByType<GuardPresentation>();var view=player.GetComponent<PlayerLook>().PlayerCamera.GetComponent<Camera>();
            var seen=new HashSet<string>();string last="";float deadline=Time.realtimeSinceStartup+130,stageStart=0;bool paused=false,tapped=false,question=false,pointing=false,walked=false;
            while(arrival.IsPlaying&&Time.realtimeSinceStartup<deadline)
            {
                if(arrival.Stage=="ChooseIdentity"&&PlayerDialogueUI.Current.IsChoosing)PlayerDialogueUI.Current.SelectChoice(0);
                if(arrival.Stage!=last){last=arrival.Stage;stageStart=Time.time;seen.Add(last);Debug.Log("ARRIVAL_STAGE "+last+" player="+player.transform.position);}
                if(last=="LookAround"&&!paused)
                {
                    paused=true;Time.timeScale=0;Vector3 forward=view.transform.forward;
                    yield return new WaitForSecondsRealtime(.15f);Assert.That(Vector3.Dot(forward,view.transform.forward),Is.GreaterThan(.99999f));Time.timeScale=3;
                }
                if(last=="ShoulderTap"&&!tapped&&Time.time-stageStart>.32f)
                {
                    tapped=true;Vector3 goal=(Vector3)typeof(GuardPresentation).GetField("target",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(guard);
                    Assert.That(Vector3.Distance(guard.HandPosition,goal),Is.LessThan(.18f),"Guard hand must reach the player's shoulder");
                }
                if(last=="ShoulderTap"&&!question&&Time.time-stageStart>1.4f){question=true;Capture(view,"NSJ_Guard_FirstConversation_v1.png");}
                if(last=="Escort"&&guard.Animator.GetCurrentAnimatorStateInfo(0).IsName("Walk"))walked=true;
                if(last=="Notebook"&&!pointing&&guard.Animator.GetInteger("Gesture")==2&&Time.time-stageStart>1.8f)
                {
                    pointing=true;var bookPoint=UnityEngine.Object.FindFirstObjectByType<ShiftNotebook>().transform.position;
                    Assert.That(Vector3.Dot(guard.FingerDirection,(bookPoint-guard.HandPosition).normalized),Is.GreaterThan(.99f),"Fingertips must point at the actual notebook");
                    Capture(view,"NSJ_Guard_PointingNotebook_v2.png");
                }
                yield return null;
            }
            Assert.That(arrival.Completed,Is.True,"Cutscene must reach the notebook; last stage="+arrival.Stage);
            Assert.That(player.HasScriptedControls,Is.False);Assert.That(PlayerDataManager.Instance.Data.run.campusArrivalSeen,Is.True);
            Assert.That(PlayerDialogueUI.IsInteractionActive,Is.False);
            Assert.That(UnityEngine.Object.FindFirstObjectByType<NightShiftJanitor.UI.HotbarUI>().GetComponent<CanvasGroup>().alpha,Is.EqualTo(1));
            Assert.That(seen,Does.Contain("ShoulderTap"));Assert.That(seen,Does.Contain("Escort"));Assert.That(seen,Does.Contain("Notebook"));
            Assert.That(tapped&&walked&&pointing,Is.True,"Tap, walk and point must all animate");
            var book=UnityEngine.Object.FindFirstObjectByType<ShiftNotebook>();Assert.That(Vector3.Distance(player.GetComponent<PlayerLook>().PlayerCamera.position,book.transform.position),Is.LessThan(3.8f));
            Assert.That(arrival.TryBegin(),Is.False);
            var screen=view.WorldToViewportPoint(book.GetComponentInChildren<Renderer>().bounds.center);Assert.That(screen.x,Is.InRange(.35f,.65f));Assert.That(screen.y,Is.InRange(.35f,.65f));
            Assert.That(Physics.Raycast(view.transform.position,(book.transform.position-view.transform.position).normalized,out var bookHit,3.8f,1<<LayerMask.NameToLayer("Interactable")),Is.True);
            Assert.That(bookHit.collider.GetComponentInParent<ShiftNotebook>(),Is.EqualTo(book));
            Capture(view,"NSJ_CampusArrival_Notebook_Final.png");
            var shop=UnityEngine.Object.FindFirstObjectByType<ShopStation>();
            var eye=shop.transform.position+shop.transform.forward*3+Vector3.up*2.6f;var face=shop.GetComponentsInChildren<Transform>().Single(t=>t.name=="Head").position;
            Assert.That(Physics.Raycast(eye,(face-eye).normalized,out var sellerHit,3.8f,1<<LayerMask.NameToLayer("Interactable")),Is.True);
            Assert.That(sellerHit.collider.GetComponentInParent<ShopStation>(),Is.EqualTo(shop));
            shop.Interact(player.gameObject);yield return null;
            var shopUI=UnityEngine.Object.FindObjectsByType<ShopUIController>(FindObjectsInactive.Include,FindObjectsSortMode.None).FirstOrDefault(ui=>ui.IsOpen);Assert.That(shopUI,Is.Not.Null,"New seller must open the actual shop UI");shopUI.CloseForCancel();
            var helper=new GameObject("Temporary verification view").AddComponent<Camera>();helper.CopyFrom(view);helper.cullingMask=~0;
            helper.transform.position=eye;helper.transform.LookAt(shop.transform.position+Vector3.up*2.5f);Capture(helper,"NSJ_Shopkeeper_Restored_v1.png");
            helper.transform.position=new Vector3(45,2.6f,-62);helper.transform.LookAt(new Vector3(45,1,-53.54f));
            var material=AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Prefabs/Environment/bench/GasStationPSX.mat");
            try{material.EnableKeyword("_EMISSION");material.SetColor("_EmissionColor",Color.white);Capture(helper,"NSJ_Benches_EmissionBefore_v1.png");}
            finally{material.DisableKeyword("_EMISSION");material.SetColor("_EmissionColor",Color.black);}
            Capture(helper,"NSJ_Benches_EmissionAfter_v1.png");UnityEngine.Object.Destroy(helper.gameObject);
            // A deliberate interruption must also return ownership of the camera and input.
            arrival.Begin();yield return null;arrival.Abort();Assert.That(player.HasScriptedControls,Is.False);
        }
        finally{Time.timeScale=1;SessionState.SetBool(SaveKey,false);SaveManager.UseDefaultSaveService();}
        yield return new ExitPlayMode();
    }
    static void Capture(Camera camera,string file)
    {
        var target=new RenderTexture(1280,720,24);target.Create();
        UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest{destination=target});
        var old=RenderTexture.active;RenderTexture.active=target;var picture=new Texture2D(1280,720,TextureFormat.RGB24,false);picture.ReadPixels(new Rect(0,0,1280,720),0,0);picture.Apply();
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(System.IO.Path.GetTempPath(),file),picture.EncodeToPNG());
        RenderTexture.active=old;UnityEngine.Object.Destroy(picture);target.Release();UnityEngine.Object.Destroy(target);
    }
}
