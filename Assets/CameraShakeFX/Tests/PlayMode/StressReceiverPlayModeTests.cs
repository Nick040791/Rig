using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace CameraShakeFX.Tests
{
    public class StressReceiverPlayModeTests
    {
        private readonly List<GameObject> _createdObjects = new List<GameObject>();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var go in _createdObjects)
            {
                if (go != null)
                {
                    Object.Destroy(go);
                }
            }
            _createdObjects.Clear();
            yield return null;
        }

        private GameObject NewGameObject(string name)
        {
            var go = new GameObject(name);
            _createdObjects.Add(go);
            return go;
        }

        private static float GetTrauma(StressReceiver receiver)
        {
            var field = typeof(StressReceiver).GetField("_trauma", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, "Expected private field _trauma");
            return (float)field.GetValue(receiver);
        }

        [UnityTest]
        public IEnumerator Update_AppliesBoundedShakeAndRestoresTransformAfterDecay()
        {
            var go = NewGameObject("ShakeTarget");
            var initialPosition = new Vector3(1f, 2f, 3f);
            go.transform.localPosition = initialPosition;
            go.transform.localRotation = Quaternion.identity;

            var receiver = go.AddComponent<StressReceiver>();
            var maxTranslation = new Vector3(0.5f, 0.4f, 0.3f);
            var maxAngular = new Vector3(8f, 9f, 10f);
            receiver.MaximumTranslationShake = maxTranslation;
            receiver.MaximumAngularShake = maxAngular;
            receiver.TraumaExponent = 1f;
            receiver.InduceStress(1f);

            var initialRotation = go.transform.localRotation;
            var maxObservedOffset = Vector3.zero;
            var maxObservedAngle = 0f;
            var sawMotion = false;

            for (var i = 0; i < 20; i++)
            {
                yield return null;

                var offset = go.transform.localPosition - initialPosition;
                maxObservedOffset = new Vector3(
                    Mathf.Max(maxObservedOffset.x, Mathf.Abs(offset.x)),
                    Mathf.Max(maxObservedOffset.y, Mathf.Abs(offset.y)),
                    Mathf.Max(maxObservedOffset.z, Mathf.Abs(offset.z)));

                var angle = Quaternion.Angle(initialRotation, go.transform.localRotation);
                maxObservedAngle = Mathf.Max(maxObservedAngle, angle);

                if (offset.sqrMagnitude > 1e-10f || angle > 1e-4f)
                {
                    sawMotion = true;
                }
            }

            Assert.IsTrue(sawMotion, "Active trauma should move and rotate the target");
            Assert.LessOrEqual(maxObservedOffset.x, maxTranslation.x + 1e-3f);
            Assert.LessOrEqual(maxObservedOffset.y, maxTranslation.y + 1e-3f);
            Assert.LessOrEqual(maxObservedOffset.z, maxTranslation.z + 1e-3f);
            Assert.LessOrEqual(maxObservedAngle, Mathf.Sqrt(8f * 8f + 9f * 9f + 10f * 10f) + 1f);

            yield return new WaitForSeconds(1.5f);
            yield return null;
            yield return null;

            Assert.AreEqual(0f, GetTrauma(receiver), 1e-5f);
            Assert.AreEqual(initialPosition.x, go.transform.localPosition.x, 1e-4f);
            Assert.AreEqual(initialPosition.y, go.transform.localPosition.y, 1e-4f);
            Assert.AreEqual(initialPosition.z, go.transform.localPosition.z, 1e-4f);
            Assert.Less(Quaternion.Angle(initialRotation, go.transform.localRotation), 0.05f);
        }

        [UnityTest]
        public IEnumerator Update_TraumaExponentScalesShakeAmplitude()
        {
            var go = NewGameObject("ExponentTarget");
            var initialPosition = go.transform.localPosition;
            var receiver = go.AddComponent<StressReceiver>();
            receiver.MaximumTranslationShake = Vector3.one;
            receiver.MaximumAngularShake = Vector3.zero;
            receiver.TraumaExponent = 2f;
            receiver.InduceStress(0.5f);

            // shake = trauma^2 = 0.25, so the translation offset must stay within 0.25 per axis.
            var maxObserved = 0f;
            for (var i = 0; i < 10; i++)
            {
                yield return null;
                var offset = go.transform.localPosition - initialPosition;
                maxObserved = Mathf.Max(maxObserved, Mathf.Abs(offset.x), Mathf.Abs(offset.y), Mathf.Abs(offset.z));
            }

            Assert.Greater(maxObserved, 1e-4f, "Trauma should produce a non-zero shake at 0.5 with exponent 2");
            Assert.LessOrEqual(maxObserved, 0.25f + 1e-3f);
        }

        [UnityTest]
        public IEnumerator InduceStress_DuringActiveShake_AddsTrauma()
        {
            var go = NewGameObject("RepeatedStressTarget");
            var receiver = go.AddComponent<StressReceiver>();

            receiver.InduceStress(0.2f);
            yield return null;
            yield return null;

            var before = GetTrauma(receiver);
            Assert.Greater(before, 0f);
            Assert.Less(before, 0.2f);

            receiver.InduceStress(0.5f);
            yield return null;

            var after = GetTrauma(receiver);
            Assert.Greater(after, 0.5f);
            Assert.LessOrEqual(after, 1f);
        }

        [UnityTest]
        public IEnumerator Update_WhenNotShaking_DoesNotModifyTransform()
        {
            var go = NewGameObject("IdleTarget");
            go.transform.localPosition = new Vector3(4f, 5f, 6f);
            go.transform.localRotation = Quaternion.Euler(15f, 30f, 45f);
            var receiver = go.AddComponent<StressReceiver>();

            var position = go.transform.localPosition;
            var rotation = go.transform.localRotation;

            yield return null;
            yield return null;

            Assert.AreEqual(position, go.transform.localPosition);
            Assert.AreEqual(rotation, go.transform.localRotation);
            Assert.AreEqual(0f, GetTrauma(receiver));
        }
    }
}
