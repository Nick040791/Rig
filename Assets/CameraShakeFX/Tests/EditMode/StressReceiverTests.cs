using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace CameraShakeFX.Tests
{
    public class StressReceiverTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private readonly List<GameObject> _createdObjects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _createdObjects)
            {
                if (go != null)
                {
                    Object.DestroyImmediate(go);
                }
            }
            _createdObjects.Clear();
        }

        private GameObject NewGameObject(string name)
        {
            var go = new GameObject(name);
            _createdObjects.Add(go);
            return go;
        }

        private StressReceiver CreateReceiver(string name)
        {
            return NewGameObject(name).AddComponent<StressReceiver>();
        }

        private static float GetTrauma(StressReceiver receiver)
        {
            return (float)GetPrivateField(receiver, "_trauma");
        }

        private static void SetTrauma(StressReceiver receiver, float value)
        {
            GetPrivateFieldInfo("_trauma").SetValue(receiver, value);
        }

        private static Vector3 GetLastPosition(StressReceiver receiver)
        {
            return (Vector3)GetPrivateField(receiver, "_lastPosition");
        }

        private static Vector3 GetLastRotation(StressReceiver receiver)
        {
            return (Vector3)GetPrivateField(receiver, "_lastRotation");
        }

        private static void SetLastState(StressReceiver receiver, Vector3 lastPosition, Vector3 lastRotation)
        {
            GetPrivateFieldInfo("_lastPosition").SetValue(receiver, lastPosition);
            GetPrivateFieldInfo("_lastRotation").SetValue(receiver, lastRotation);
        }

        private static object GetPrivateField(object target, string fieldName)
        {
            return GetPrivateFieldInfo(fieldName).GetValue(target);
        }

        private static FieldInfo GetPrivateFieldInfo(string fieldName)
        {
            var field = typeof(StressReceiver).GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, "Expected private field " + fieldName);
            return field;
        }

        private static void InvokeUpdate(StressReceiver receiver)
        {
            var update = typeof(StressReceiver).GetMethod("Update", PrivateInstance);
            Assert.IsNotNull(update, "Expected private Update method");
            update.Invoke(receiver, null);
        }

        [Test]
        public void Defaults_MatchPublishedDocumentation()
        {
            var receiver = CreateReceiver("Defaults");

            Assert.AreEqual(1f, receiver.TraumaExponent);
            Assert.AreEqual(new Vector3(5f, 5f, 5f), receiver.MaximumAngularShake);
            Assert.AreEqual(new Vector3(0.75f, 0.75f, 0.75f), receiver.MaximumTranslationShake);
            Assert.AreEqual(0f, GetTrauma(receiver));
            Assert.AreEqual(Vector3.zero, GetLastPosition(receiver));
            Assert.AreEqual(Vector3.zero, GetLastRotation(receiver));
        }

        [Test]
        public void ConfigurationFields_RoundTripValues()
        {
            var receiver = CreateReceiver("Configured");

            receiver.TraumaExponent = 2.5f;
            receiver.MaximumAngularShake = new Vector3(1f, 2f, 3f);
            receiver.MaximumTranslationShake = new Vector3(0.1f, 0.2f, 0.3f);

            Assert.AreEqual(2.5f, receiver.TraumaExponent);
            Assert.AreEqual(new Vector3(1f, 2f, 3f), receiver.MaximumAngularShake);
            Assert.AreEqual(new Vector3(0.1f, 0.2f, 0.3f), receiver.MaximumTranslationShake);
        }

        [Test]
        public void InduceStress_AccumulatesAndClampsBetweenZeroAndOne()
        {
            var receiver = CreateReceiver("Clamp");

            receiver.InduceStress(0.25f);
            Assert.AreEqual(0.25f, GetTrauma(receiver), 1e-5f);

            receiver.InduceStress(0.5f);
            Assert.AreEqual(0.75f, GetTrauma(receiver), 1e-5f);

            receiver.InduceStress(1f);
            Assert.AreEqual(1f, GetTrauma(receiver), 1e-5f);

            receiver.InduceStress(10f);
            Assert.AreEqual(1f, GetTrauma(receiver), 1e-5f);
        }

        [Test]
        public void InduceStress_NegativeStressReducesTraumaAndClampsAtZero()
        {
            var receiver = CreateReceiver("Negative");

            receiver.InduceStress(0.4f);
            receiver.InduceStress(-0.15f);
            Assert.AreEqual(0.25f, GetTrauma(receiver), 1e-5f);

            receiver.InduceStress(-5f);
            Assert.AreEqual(0f, GetTrauma(receiver), 1e-5f);
        }

        [Test]
        public void Update_WithoutTrauma_LeavesTransformUntouched()
        {
            var go = NewGameObject("Idle");
            go.transform.localPosition = new Vector3(1f, 2f, 3f);
            go.transform.localRotation = Quaternion.Euler(10f, 20f, 30f);
            var receiver = go.AddComponent<StressReceiver>();

            var position = go.transform.localPosition;
            var rotation = go.transform.localRotation;

            InvokeUpdate(receiver);
            InvokeUpdate(receiver);

            Assert.AreEqual(position, go.transform.localPosition);
            Assert.AreEqual(rotation, go.transform.localRotation);
            Assert.AreEqual(Vector3.zero, GetLastPosition(receiver));
            Assert.AreEqual(Vector3.zero, GetLastRotation(receiver));
        }

        [Test]
        public void Update_WhenTraumaReachesZero_ClearsAppliedOffsetAndRotation()
        {
            var go = NewGameObject("Cleanup");
            var initialPosition = new Vector3(1f, 2f, 3f);
            var initialEuler = new Vector3(10f, 20f, 30f);
            var lastPosition = new Vector3(0.5f, 0.25f, -0.75f);
            var lastRotation = new Vector3(1f, 2f, 3f);

            go.transform.localPosition = initialPosition;
            go.transform.localRotation = Quaternion.Euler(initialEuler);
            var receiver = go.AddComponent<StressReceiver>();

            // Simulate the state left by the last frame with active trauma.
            SetLastState(receiver, lastPosition, lastRotation);
            SetTrauma(receiver, 0f);
            go.transform.localPosition = initialPosition + lastPosition;
            go.transform.localRotation = Quaternion.Euler(initialEuler + lastRotation);

            InvokeUpdate(receiver);

            Assert.AreEqual(initialPosition.x, go.transform.localPosition.x, 1e-4f);
            Assert.AreEqual(initialPosition.y, go.transform.localPosition.y, 1e-4f);
            Assert.AreEqual(initialPosition.z, go.transform.localPosition.z, 1e-4f);
            Assert.Less(Quaternion.Angle(Quaternion.Euler(initialEuler), go.transform.localRotation), 0.05f);
            Assert.AreEqual(Vector3.zero, GetLastPosition(receiver));
            Assert.AreEqual(Vector3.zero, GetLastRotation(receiver));
        }
    }
}
