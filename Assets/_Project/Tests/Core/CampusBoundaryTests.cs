using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using NightShiftJanitor.Core;

public sealed class CampusBoundaryTests
{
    const string Scene="Assets/Scenes/MainScene.unity";
    [Test] public void BoundariesAreInvisibleSolidStaticAndLeaveImportantLocationsClear()
    {
        EditorSceneManager.OpenScene(Scene);var root=GameObject.Find("Campus Invisible Boundaries");Assert.That(root,Is.Not.Null);
        Assert.That(root.GetComponentsInChildren<Renderer>().Length,Is.Zero);
        var boxes=root.GetComponentsInChildren<BoxCollider>();Assert.That(boxes.Length,Is.GreaterThanOrEqualTo(14));
        foreach(var box in boxes){Assert.That(box.isTrigger,Is.False);Assert.That(box.enabled&&box.gameObject.isStatic,Is.True);Assert.That(box.bounds.max.y,Is.GreaterThan(10));}
        foreach(var point in new[]{new Vector3(45.3f,0,24.14f),new Vector3(76,0,43),new Vector3(76,0,31),new Vector3(64,0,30),new Vector3(77.43f,0,59.7f),new Vector3(74.3f,0,61.55f)})
            Assert.That(Physics.OverlapCapsule(point+Vector3.up*.6f,point+Vector3.up*2.55f,.5f).Any(c=>c.transform.IsChildOf(root.transform)),Is.False,"Blocked spawn, arrival, notebook or shop position: "+point);
    }
    [TestCase(0.05f)]
    [TestCase(1.25f)]
    public void PlayerCannotCrossPerimeterParkingOrAlleyEvenWhileJumping(float footHeight)
    {
        EditorSceneManager.OpenScene(Scene);var root=GameObject.Find("Campus Invisible Boundaries");
        var player=Object.FindFirstObjectByType<PlayerController>();var capsule=player.GetComponent<CharacterController>();
        Vector3 initial=player.transform.position;
        var disabled=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.enabled&&c!=capsule&&!c.transform.IsChildOf(root.transform)&&c.name!="IUH_Campus_Ground"&&c.name!="IUH_Road_Ground").ToArray();
        foreach(var c in disabled)c.enabled=false;Physics.SyncTransforms();
        try
        {
            var perimeter=root.transform.Find("Outer Perimeter").GetComponentsInChildren<BoxCollider>();
            foreach(string side in new[]{"East","West","North","South"})
            {
                var box=perimeter.Where(c=>c.name.EndsWith(side)).OrderByDescending(c=>Mathf.Max(c.bounds.size.x,c.bounds.size.z)).First();
                Vector3 outward=side=="East"?Vector3.right:side=="West"?Vector3.left:side=="North"?Vector3.forward:Vector3.back;
                Probe(capsule,box,outward,footHeight,false);
            }
            foreach(string name in new[]{"Parking Basement Ramp","Parking Front Stairs","Parking Rear West Stairs","Parking Rear East Stairs"})
            {
                var box=root.GetComponentsInChildren<BoxCollider>().Single(c=>c.name==name);
                Probe(capsule,box,name.Contains("Rear")?Vector3.back:Vector3.forward,footHeight,true);
            }
            Probe(capsule,root.GetComponentsInChildren<BoxCollider>().Single(c=>c.name=="Alley Between FCG And Fence"),Vector3.right,footHeight,true);
        }
        finally
        {
            capsule.enabled=false;player.transform.position=initial;capsule.enabled=true;
            foreach(var c in disabled)if(c)c.enabled=true;Physics.SyncTransforms();
        }
    }
    static void Probe(CharacterController capsule,BoxCollider box,Vector3 normal,float footHeight,bool entering)
    {
        float half=normal.x!=0?box.bounds.extents.x:box.bounds.extents.z;
        Vector3 point=box.bounds.center+normal*(entering?half+capsule.radius+.9f:-half-capsule.radius-.9f);
        point.y=footHeight-capsule.center.y+capsule.height*.5f;
        capsule.enabled=false;capsule.transform.position=point;capsule.enabled=true;Physics.SyncTransforms();
        Vector3 direction=entering?-normal:normal;
        for(int i=0;i<40;i++)capsule.Move(direction*.2f);
        float signed=Vector3.Dot(capsule.transform.position-box.bounds.center,normal);
        Assert.That(entering?signed-half:-half-signed,Is.GreaterThan(.3f),"Player crossed "+box.name+" at foot height "+footHeight);
    }
}
