using NUnit.Framework;
using NightShiftJanitor.Gameplay.TimeShift;
using System.IO;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class AbnormalContextTests
    {
        [Test]
        public void AreaUsesLocalBoundsAndDoesNotTriggerAnEvent()
        {
            GameObject areaObject = new("Area");
            try
            {
                AbnormalArea area = areaObject.AddComponent<AbnormalArea>();
                areaObject.transform.position = new Vector3(10f, 0f, 4f);
                areaObject.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

                var serialized = new UnityEditor.SerializedObject(area);
                var bounds = serialized.FindProperty("bounds");
                bounds.arraySize = 1;
                bounds.GetArrayElementAtIndex(0).FindPropertyRelative("m_Center").vector3Value = Vector3.zero;
                bounds.GetArrayElementAtIndex(0).FindPropertyRelative("m_Extent").vector3Value = new Vector3(2f, 1f, 3f);
                serialized.ApplyModifiedPropertiesWithoutUndo();

                Assert.That(area.Contains(areaObject.transform.TransformPoint(new Vector3(1.5f, 0f, 0f))), Is.True);
                Assert.That(area.Contains(areaObject.transform.TransformPoint(new Vector3(2.1f, 0f, 0f))), Is.False);
                Assert.That(area.IsProtected(Vector3.zero), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(areaObject);
            }
        }

        [Test]
        public void ContextPreservesRuntimeOnlySnapshotValues()
        {
            var context = new AbnormalContext(
                2,
                ShiftPhase.IN_PROGRESS,
                21.5f,
                0.7f,
                new Vector3(1f, 2f, 3f),
                new Vector3(4f, 5f, 6f),
                Vector3.forward,
                null,
                true,
                null,
                55,
                null);

            Assert.That(context.Day, Is.EqualTo(2));
            Assert.That(context.GameHour, Is.EqualTo(21.5f));
            Assert.That(context.MissionAccepted, Is.True);
            Assert.That(context.CurrentStress, Is.EqualTo(55));
            Assert.That(context.HasPlacementAnchor, Is.False);
            Assert.That(context.SkipPresentationEntryDelay, Is.False);
        }

        [Test]
        public void PlacementSnapshotCanBeAddedWithoutChangingTheOriginalContext()
        {
            var context = new AbnormalContext(
                1,
                ShiftPhase.IN_PROGRESS,
                21f,
                0.5f,
                Vector3.zero,
                Vector3.up,
                Vector3.forward,
                null,
                true,
                null,
                70,
                null);

            AbnormalContext encounter = context.WithPlacement(
                new Vector3(2f, 0f, -3f),
                0.75f,
                100f,
                true,
                true);

            Assert.That(context.HasPlacementAnchor, Is.False);
            Assert.That(encounter.HasPlacementAnchor, Is.True);
            Assert.That(encounter.PlacementAnchor, Is.EqualTo(new Vector3(2f, 0f, -3f)));
            Assert.That(encounter.PlacementRadius, Is.EqualTo(0.75f));
            Assert.That(encounter.PlacementLookAwayAngle, Is.EqualTo(100f));
            Assert.That(encounter.RequirePlacementBehindCamera, Is.True);
            Assert.That(encounter.SkipPresentationEntryDelay, Is.True);
        }

        [Test]
        public void SampleSceneRegistersTheDayOneProfileAndContextReferences()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity");

            Assert.That(scene, Does.Contain("dayBootstrapper: {fileID: 2116133371}"));
            Assert.That(scene, Does.Contain("playerCamera: {fileID: 330585545}"));
            Assert.That(scene, Does.Contain("dayProfiles:"));
            Assert.That(scene, Does.Contain("- dayNumber: 1"));
            Assert.That(scene, Does.Contain("areas: []"));
        }
    }
}
