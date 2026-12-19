using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace CameraShakeFX.Tests
{
    public class TraumaInducerTests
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

        private TraumaInducer CreateInducer(string name, Vector3 position)
        {
            var go = NewGameObject(name);
            go.transform.position = position;
            return go.AddComponent<TraumaInducer>();
        }

        private StressReceiver CreateReceiver(string name, Vector3 position)
        {
            var go = NewGameObject(name);
            go.transform.position = position;
            return go.AddComponent<StressReceiver>();
        }

        private static float GetTrauma(StressReceiver receiver)
        {
            var field = typeof(StressReceiver).GetField("_trauma", PrivateInstance);
            Assert.IsNotNull(field, "Expected private field _trauma");
            return (float)field.GetValue(receiver);
        }

        private static IEnumerator GetStartRoutine(TraumaInducer inducer)
        {
            var start = typeof(TraumaInducer).GetMethod("Start", PrivateInstance);
            Assert.IsNotNull(start, "Expected private Start coroutine");
            var routine = start.Invoke(inducer, null) as IEnumerator;
            Assert.IsNotNull(routine, "Start did not return an IEnumerator");
            return routine;
        }

        private static void RunStartRoutine(TraumaInducer inducer)
        {
            var routine = GetStartRoutine(inducer);
            Assert.IsTrue(routine.MoveNext(), "Expected Start to yield the configured delay");
            Assert.IsInstanceOf<WaitForSeconds>(routine.Current);
            Assert.IsFalse(routine.MoveNext(), "Expected Start to finish after applying stress");
        }

        [Test]
        public void Defaults_MatchPublishedDocumentation()
        {
            var inducer = CreateInducer("Defaults", Vector3.zero);

            Assert.AreEqual(1f, inducer.Delay);
            Assert.AreEqual(0.6f, inducer.MaximumStress);
            Assert.AreEqual(45f, inducer.Range);
        }

        [Test]
        public void ConfigurationFields_RoundTripValues()
        {
            var inducer = CreateInducer("Configured", Vector3.zero);

            inducer.Delay = 2.5f;
            inducer.MaximumStress = 0.9f;
            inducer.Range = 12f;

            Assert.AreEqual(2.5f, inducer.Delay);
            Assert.AreEqual(0.9f, inducer.MaximumStress);
            Assert.AreEqual(12f, inducer.Range);
        }

        [Test]
        public void Start_YieldsDelayBeforeApplyingStress()
        {
            var inducer = CreateInducer("Delayed", Vector3.zero);
            inducer.Delay = 1.5f;
            var receiver = CreateReceiver("Receiver", Vector3.zero);

            var routine = GetStartRoutine(inducer);

            Assert.IsTrue(routine.MoveNext());
            Assert.IsInstanceOf<WaitForSeconds>(routine.Current);
            Assert.AreEqual(0f, GetTrauma(receiver), 1e-6f, "Stress must not be applied before the delay");

            Assert.IsFalse(routine.MoveNext());
            Assert.AreEqual(0.6f, GetTrauma(receiver), 1e-5f);
        }

        [Test]
        public void Start_StressFallsOffWithSquaredDistanceWithinRange()
        {
            var inducer = CreateInducer("Inducer", Vector3.zero);
            inducer.Delay = 0f;
            inducer.MaximumStress = 0.8f;
            inducer.Range = 10f;

            var atZero = CreateReceiver("AtZero", Vector3.zero);
            var atHalfRange = CreateReceiver("AtHalfRange", new Vector3(5f, 0f, 0f));
            var atEight = CreateReceiver("AtEight", new Vector3(0f, 0f, 8f));
            var atRange = CreateReceiver("AtRange", new Vector3(10f, 0f, 0f));
            var beyondRange = CreateReceiver("BeyondRange", new Vector3(10.1f, 0f, 0f));

            RunStartRoutine(inducer);

            // stress = (1 - (distance / Range)^2) * MaximumStress
            Assert.AreEqual(0.8f, GetTrauma(atZero), 1e-5f);
            Assert.AreEqual(0.8f * 0.75f, GetTrauma(atHalfRange), 1e-5f);
            Assert.AreEqual(0.8f * 0.36f, GetTrauma(atEight), 1e-5f);
            Assert.AreEqual(0f, GetTrauma(atRange), 1e-5f);
            Assert.AreEqual(0f, GetTrauma(beyondRange), 1e-5f);
        }

        [Test]
        public void Start_AccumulatesStressAndClampsAtOne()
        {
            var inducer = CreateInducer("Inducer", Vector3.zero);
            inducer.Delay = 0f;
            inducer.MaximumStress = 0.6f;
            inducer.Range = 10f;
            var receiver = CreateReceiver("Receiver", Vector3.zero);
            receiver.InduceStress(0.8f);

            RunStartRoutine(inducer);

            Assert.AreEqual(1f, GetTrauma(receiver), 1e-5f);
        }

        [Test]
        public void Start_FindsChildReceiversAndIgnoresInactiveReceivers()
        {
            var inducer = CreateInducer("Inducer", Vector3.zero);
            inducer.Delay = 0f;
            inducer.MaximumStress = 0.8f;
            inducer.Range = 10f;

            var parent = NewGameObject("Parent");
            parent.transform.position = Vector3.zero;
            var child = new GameObject("ChildReceiver");
            child.transform.SetParent(parent.transform, false);
            child.transform.position = new Vector3(3f, 4f, 0f);
            var childReceiver = child.AddComponent<StressReceiver>();

            var inactive = NewGameObject("InactiveReceiver");
            inactive.transform.position = Vector3.zero;
            var inactiveReceiver = inactive.AddComponent<StressReceiver>();
            inactive.SetActive(false);

            RunStartRoutine(inducer);

            Assert.AreEqual(0.8f * 0.75f, GetTrauma(childReceiver), 1e-5f);
            Assert.AreEqual(0f, GetTrauma(inactiveReceiver), 1e-5f);
        }

        [Test]
        public void Start_LargeSceneWithManyUnrelatedObjects_FindsReceiversCorrectly()
        {
            const int fillerCount = 5000;
            var root = NewGameObject("LargeSceneRoot");
            for (var i = 0; i < fillerCount; i++)
            {
                var filler = new GameObject("Filler_" + i);
                filler.transform.SetParent(root.transform, false);
                filler.transform.position = new Vector3(i % 100, (i / 100) % 100, 0f);
            }

            var inducer = CreateInducer("Inducer", Vector3.zero);
            inducer.Delay = 0f;
            inducer.MaximumStress = 0.8f;
            inducer.Range = 10f;

            var nearReceiver = CreateReceiver("NearReceiver", new Vector3(3f, 4f, 0f));
            var farReceiver = CreateReceiver("FarReceiver", new Vector3(25f, 0f, 0f));

            var routine = GetStartRoutine(inducer);
            Assert.IsTrue(routine.MoveNext());

            var stopwatch = Stopwatch.StartNew();
            Assert.IsFalse(routine.MoveNext());
            stopwatch.Stop();

            Assert.AreEqual(0.8f * 0.75f, GetTrauma(nearReceiver), 1e-5f);
            Assert.AreEqual(0f, GetTrauma(farReceiver), 1e-5f);
            Assert.Less(stopwatch.Elapsed.TotalSeconds, 5.0,
                "Receivers should be found in a large scene without pathological stalls");
            Debug.Log("TraumaInducer synthetic large-scene scan (" + fillerCount + " filler objects): " +
                      stopwatch.Elapsed.TotalMilliseconds.ToString("F1") + " ms");
        }
    }
}
