using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.Rendering.Editor
{
    public sealed class GuidancePolicyTests
    {
        GameObject root;
        Material material;
        static void Set(object o,string n,object v)=>o.GetType().GetField(n,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(o,v);
        static object Call(object o,string n,params object[] a)=>o.GetType().GetMethod(n,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(o,a);
        [SetUp] public void Setup()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            root=GameObject.CreatePrimitive(PrimitiveType.Cube);
            material=new Material(Shader.Find("NightShiftJanitor/GuidanceSilhouetteMask"));
        }
        [TearDown] public void Cleanup(){UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(material);}
        [TestCase(GuidanceRole.Door,1)] [TestCase(GuidanceRole.Elevator,1)]
        [TestCase(GuidanceRole.Note,0)] [TestCase(GuidanceRole.Flashlight,0)]
        [TestCase(GuidanceRole.ElevatorButton,0)] [TestCase(GuidanceRole.ElevatorCallButton,0)]
        [TestCase(GuidanceRole.Objective,0)] [TestCase(GuidanceRole.Cart,0)]
        public void OnlyEnvironmentUsesViewFacingMask(GuidanceRole role,int frontOnly)
        {
            var target=root.AddComponent<GuidanceTarget>();
            Call(target,"Configure",role,material,root.GetComponentsInChildren<MeshFilter>());
            target.SetHighlighted(true);
            Assert.That(target.OutlineRenderers.Count,Is.EqualTo(1));
            var properties=new MaterialPropertyBlock();target.OutlineRenderers[0].GetPropertyBlock(properties);
            Assert.That(properties.GetFloat("_GuidanceFrontOnly"),Is.EqualTo(frontOnly));
            Assert.That(target.IsHighlighted,Is.True);
            target.enabled=false;
            // These are Edit Mode fixtures; Unity does not dispatch runtime lifecycle callbacks.
            Call(target,"OnDisable");
            Assert.That(target.IsHighlighted,Is.False);
            Assert.That(target.OutlineRenderers[0].gameObject.activeSelf,Is.False);
        }
        [TestCase(ObjectiveId.CollectCan)] [TestCase(ObjectiveId.CleanPuddle)]
        [TestCase(ObjectiveId.SweepTrash)] [TestCase(ObjectiveId.CleanBlood)]
        [TestCase(ObjectiveId.CleanBoard)]
        public void CleaningObjectivesCannotGenerateOrEnableHighlight(ObjectiveId objective)
        {
            var target=root.AddComponent<GuidanceTarget>();Set(target,"objective",objective);
            Call(target,"Configure",GuidanceRole.Objective,material,root.GetComponentsInChildren<MeshFilter>());
            target.SetHighlighted(true);
            Assert.That(target.IsHighlighted,Is.False);Assert.That(target.OutlineRenderers,Is.Empty);
        }
        [Test] public void MissingShaderAfterReloadCannotKeepDestroyedPass()
        {
            var feature=ScriptableObject.CreateInstance<GuidanceOutlineRendererFeature>();
            try
            {
                Set(feature,"maskShader",Shader.Find("NightShiftJanitor/GuidanceSilhouetteMask"));
                Set(feature,"compositeShader",Shader.Find("NightShiftJanitor/GuidanceOutlineComposite"));
                feature.Create();
                var pass=feature.GetType().GetField("_pass",BindingFlags.NonPublic|BindingFlags.Instance);
                Assert.That(pass.GetValue(feature),Is.Not.Null);
                Set(feature,"maskShader",null);feature.Create();
                Assert.That(pass.GetValue(feature),Is.Null);
            }
            finally{feature.Dispose();UnityEngine.Object.DestroyImmediate(feature);}
        }
        [Test] public void WaterSizesAreVariedBoundedAndRepeatWithTheSeed()
        {
            var setup=typeof(DayBootstrapper).Assembly.GetType("NightShiftJanitor.Gameplay.DailyPuddleTaskSetup");
            var randomSize=setup.GetMethod("RandomSize",BindingFlags.Static|BindingFlags.NonPublic);
            var a=new System.Random(1234);var b=new System.Random(1234);
            var values=Enumerable.Range(0,100).Select(_=>(float)randomSize.Invoke(null,new object[]{a,2.34f})).ToArray();
            var restored=Enumerable.Range(0,100).Select(_=>(float)randomSize.Invoke(null,new object[]{b,2.34f})).ToArray();
            Assert.That(values,Is.EqualTo(restored));Assert.That(values.Min(),Is.GreaterThanOrEqualTo(.9f));
            Assert.That(values.Max(),Is.LessThanOrEqualTo(2.34f));Assert.That(values.Distinct().Count(),Is.GreaterThan(90));
        }
        [Test] public void MaximumWaterSizeUsesActualSweepSideInsteadOfRotatedBoundingBox()
        {
            var sweep=root.AddComponent<TaskInteractable>();Set(sweep,"objectiveId",ObjectiveId.SweepTrash);
            root.transform.localScale=new Vector3(1.65f,.01f,1.65f);root.transform.rotation=Quaternion.Euler(0,45,0);
            var setup=typeof(DayBootstrapper).Assembly.GetType("NightShiftJanitor.Gameplay.DailyPuddleTaskSetup");
            float maximum=(float)setup.GetMethod("MaximumSize",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{root.scene});
            Assert.That(maximum,Is.EqualTo(1.65f).Within(.002f));
        }
        [TestCase(128)] [TestCase(256)]
        public void OutlineStaysWithinFivePixelsEvenWithStaleBlitDimensions(int resolution)
        {
            var mask=new Texture2D(resolution,resolution,TextureFormat.RGBA32,false,true){filterMode=FilterMode.Point};
            var colors=new Color32[resolution*resolution];
            int low=resolution/3,high=2*resolution/3;
            for(int y=low;y<=high;y++)for(int x=low;x<=high;x++)colors[y*resolution+x]=new Color32(255,255,255,255);
            mask.SetPixels32(colors);mask.Apply();
            var outline=new Material(Shader.Find("NightShiftJanitor/GuidanceOutlineComposite"));
            var rt=new RenderTexture(resolution,resolution,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var previous=RenderTexture.active;var result=new Texture2D(resolution,resolution,TextureFormat.RGBA32,false,true);
            try
            {
                rt.Create();RenderTexture.active=rt;GL.Clear(false,true,Color.black);
                outline.SetTexture("_BlitTexture",mask);outline.SetVector("_BlitScaleBias",new Vector4(1,1,0,0));
                outline.SetVector("_BlitTexture_TexelSize",new Vector4(.125f,.125f,8,8));
                outline.SetVector("_GuidanceMaskTexelSize",new Vector4(1f/resolution,1f/resolution,resolution,resolution));
                outline.SetPass(0);Graphics.DrawProceduralNow(MeshTopology.Triangles,3);
                result.ReadPixels(new Rect(0,0,resolution,resolution),0,0);result.Apply();
                int lit=0,far=0;
                var pixels=result.GetPixels32();
                for(int y=0;y<resolution;y++)for(int x=0;x<resolution;x++)
                    if(pixels[y*resolution+x].g>10)
                    {lit++;if(x<low-6||x>high+6||y<low-6||y>high+6)far++;}
                Assert.That(lit,Is.GreaterThan(30),"The test must actually render the outline.");
                Assert.That(far,Is.Zero,"A resized/load frame must not spread cyan across the screen.");
            }
            finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(mask);UnityEngine.Object.DestroyImmediate(outline);rt.Release();UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(result);}
        }
    }
}
