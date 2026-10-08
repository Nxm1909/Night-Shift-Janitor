using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class MovingTableRandomnessTests
    {
        private readonly List<GameObject> _objects = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject gameObject in _objects)
            {
                if (gameObject != null)
                {
                    UnityEngine.Object.DestroyImmediate(gameObject);
                }
            }

            _objects.Clear();
        }

        [Test]
        public void AuthoredFurnitureGroupPreparesBoundedVariantAndRestores()
        {
            GameObject eventObject = CreateObject("Moving Table Event");
            MovingTableAnimation animation = eventObject.AddComponent<MovingTableAnimation>();
            GameObject furniture = GameObject.CreatePrimitive(PrimitiveType.Cube);
            furniture.name = "DeskCandidate";
            furniture.transform.position = new Vector3(3f, 0f, 0f);
            _objects.Add(furniture);
            Vector3 initialPosition = furniture.transform.position;

            SetFurnitureGroups(animation, furniture.transform, criticalMissionObject: false);
            Assert.That(animation.TryPrepare(default, new System.Random(7)), Is.True);
            Assert.That(animation.TryPlayPrepared(), Is.True);

            animation.ResetToInitialState();

            Assert.That(furniture.transform.position, Is.EqualTo(initialPosition));
        }

        [Test]
        public void CriticalFurnitureIsExcludedFromPreparedCandidates()
        {
            GameObject eventObject = CreateObject("Moving Table Event");
            MovingTableAnimation animation = eventObject.AddComponent<MovingTableAnimation>();
            GameObject furniture = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _objects.Add(furniture);

            SetFurnitureGroups(animation, furniture.transform, criticalMissionObject: true);

            Assert.That(animation.TryPrepare(default, new System.Random(7)), Is.False);
        }

        [Test]
        public void LiftHoverCanPrepareThreeTargetsAndRestoreAllTransforms()
        {
            GameObject eventObject = CreateObject("Moving Table Event");
            MovingTableAnimation animation = eventObject.AddComponent<MovingTableAnimation>();
            Transform[] targets =
            {
                CreateFurniture("DeskLiftA", new Vector3(3f, 0f, 0f)).transform,
                CreateFurniture("ChairLiftB", new Vector3(5f, 0f, 0f)).transform,
                CreateFurniture("ChairLiftC", new Vector3(7f, 0f, 0f)).transform
            };
            Vector3[] initialPositions = Array.ConvertAll(targets, target => target.position);

            SetFurnitureGroups(animation, targets, criticalMissionObject: false, allowSlide: false, allowRotate: false, allowLift: true, minimumTargetCount: 3, maximumTargetCount: 3);

            Assert.That(animation.TryPrepare(default, new System.Random(7)), Is.True);
            FieldInfo preparedVariant = typeof(MovingTableAnimation).GetField("_preparedVariant", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo preparedParts = typeof(MovingTableAnimation).GetField("_preparedParts", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(preparedVariant.GetValue(animation).ToString(), Is.EqualTo("LiftHover"));
            Assert.That(((Array)preparedParts.GetValue(animation)).Length, Is.EqualTo(3));
            Assert.That(animation.TryPlayPrepared(), Is.True);

            animation.ResetToInitialState();

            for (int index = 0; index < targets.Length; index++)
            {
                Assert.That(targets[index].position, Is.EqualTo(initialPositions[index]));
            }
        }

        private void SetFurnitureGroups(MovingTableAnimation animation, Transform target, bool criticalMissionObject)
        {
            SetFurnitureGroups(
                animation,
                new[] { target },
                criticalMissionObject,
                allowSlide: true,
                allowRotate: true,
                allowLift: true,
                minimumTargetCount: 1,
                maximumTargetCount: 1);
        }

        private void SetFurnitureGroups(
            MovingTableAnimation animation,
            Transform[] targets,
            bool criticalMissionObject,
            bool allowSlide,
            bool allowRotate,
            bool allowLift,
            int minimumTargetCount,
            int maximumTargetCount)
        {
            Type groupType = typeof(MovingTableAnimation).GetNestedType("FurnitureGroup", BindingFlags.NonPublic);
            Type memberType = typeof(MovingTableAnimation).GetNestedType("FurnitureMember", BindingFlags.NonPublic);
            IList members = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(memberType));
            foreach (Transform target in targets)
            {
                object member = Activator.CreateInstance(memberType);
                Set(member, "target", target);
                Set(member, "criticalMissionObject", criticalMissionObject);
                Set(member, "allowSlide", allowSlide);
                Set(member, "allowRotate", allowRotate);
                Set(member, "allowLift", allowLift);
                members.Add(member);
            }

            object group = Activator.CreateInstance(groupType);
            Set(group, "members", members);
            Set(group, "minimumTargetCount", minimumTargetCount);
            Set(group, "maximumTargetCount", maximumTargetCount);

            IList groups = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(groupType));
            groups.Add(group);
            Set(animation, "furnitureGroups", groups);
        }

        private GameObject CreateFurniture(string objectName, Vector3 position)
        {
            GameObject furniture = GameObject.CreatePrimitive(PrimitiveType.Cube);
            furniture.name = objectName;
            furniture.transform.position = position;
            _objects.Add(furniture);
            return furniture;
        }

        private GameObject CreateObject(string objectName)
        {
            GameObject gameObject = new(objectName);
            _objects.Add(gameObject);
            return gameObject;
        }

        private static void Set(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing field {fieldName}");
            field.SetValue(target, value);
        }
    }
}
