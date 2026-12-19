using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace CameraShakeFX.Tests
{
    public class TraumaInducerPlayModeTests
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
        public IEnumerator Start_AppliesStressAfterDelayWithinRange()
        {
            var inducerGo = NewGameObject("Inducer");
            var inducer = inducerGo.AddComponent<TraumaInducer>();
            inducer.Delay = 0.3f;
            inducer.MaximumStress = 0.8f;
            inducer.Range = 10f;

            var near = NewGameObject("NearReceiver");
            near.transform.position = new Vector3(3f, 4f, 0f);
            var nearReceiver = near.AddComponent<StressReceiver>();
            nearReceiver.enabled = false;

            var atRange = NewGameObject("AtRangeReceiver");
            atRange.transform.position = new Vector3(10f, 0f, 0f);
            var atRangeReceiver = atRange.AddComponent<StressReceiver>();
            atRangeReceiver.enabled = false;

            var far = NewGameObject("FarReceiver");
            far.transform.position = new Vector3(25f, 0f, 0f);
            var farReceiver = far.AddComponent<StressReceiver>();
            farReceiver.enabled = false;

            yield return null;
            Assert.AreEqual(0f, GetTrauma(nearReceiver), 1e-6f, "Stress should wait for Delay");

            var deadline = Time.time + 3f;
            while (GetTrauma(nearReceiver) <= 0f && Time.time < deadline)
            {
                yield return null;
            }

            Assert.AreEqual(0.8f * 0.75f, GetTrauma(nearReceiver), 1e-4f);
            Assert.AreEqual(0f, GetTrauma(atRangeReceiver), 1e-5f);
            Assert.AreEqual(0f, GetTrauma(farReceiver), 1e-5f);
        }

        [UnityTest]
        public IEnumerator Start_PlaysOwnAndChildParticleSystems()
        {
            var inducerGo = NewGameObject("Explosion");
            var ownParticles = inducerGo.AddComponent<ParticleSystem>();
            var ownMain = ownParticles.main;
            ownMain.playOnAwake = false;

            var childGo = new GameObject("ChildParticles");
            childGo.transform.SetParent(inducerGo.transform, false);
            _createdObjects.Add(childGo);
            var childParticles = childGo.AddComponent<ParticleSystem>();
            var childMain = childParticles.main;
            childMain.playOnAwake = false;

            ownParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            childParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var inducer = inducerGo.AddComponent<TraumaInducer>();
            inducer.Delay = 0.1f;
            inducer.MaximumStress = 0f;
            inducer.Range = 0f;

            yield return null;
            Assert.IsFalse(ownParticles.isPlaying);
            Assert.IsFalse(childParticles.isPlaying);

            var deadline = Time.time + 3f;
            while ((!ownParticles.isPlaying || !childParticles.isPlaying) && Time.time < deadline)
            {
                yield return null;
            }

            Assert.IsTrue(ownParticles.isPlaying, "TraumaInducer should play the ParticleSystem on its own GameObject");
            Assert.IsTrue(childParticles.isPlaying, "TraumaInducer should play child ParticleSystems");
        }

        [UnityTest]
        public IEnumerator Start_LargeScene_UsesRegisteredReceiversWithoutSceneScan()
        {
            const int fillerCount = 5000;
            var root = NewGameObject("LargeSceneRoot");
            for (var i = 0; i < fillerCount; i++)
            {
                var filler = new GameObject("Filler_" + i);
                filler.transform.SetParent(root.transform, false);
                filler.transform.position = new Vector3(i % 100, (i / 100) % 100, 0f);
            }

            var inducerGo = NewGameObject("LargeSceneInducer");
            inducerGo.transform.position = Vector3.zero;
            inducerGo.SetActive(false);
            var inducer = inducerGo.AddComponent<TraumaInducer>();
            inducer.Delay = 0f;
            inducer.MaximumStress = 0.8f;
            inducer.Range = 10f;

            var registeredGo = NewGameObject("RegisteredNearReceiver");
            registeredGo.transform.position = new Vector3(3f, 4f, 0f);
            var registeredReceiver = registeredGo.AddComponent<StressReceiver>();
            registeredReceiver.enabled = false;

            var farGo = NewGameObject("RegisteredFarReceiver");
            farGo.transform.position = new Vector3(25f, 0f, 0f);
            var farReceiver = farGo.AddComponent<StressReceiver>();
            farReceiver.enabled = false;

            var unregisteredGo = NewGameObject("UnregisteredNearReceiver");
            unregisteredGo.transform.position = Vector3.zero;
            var unregisteredReceiver = unregisteredGo.AddComponent<StressReceiver>();
            unregisteredReceiver.enabled = false;

            var registryField = typeof(StressReceiver).GetField("_registeredReceivers",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(registryField, "Expected StressReceiver receiver registry");
            var registry = registryField.GetValue(null) as List<StressReceiver>;
            Assert.IsNotNull(registry, "Expected receiver registry to be a List<StressReceiver>");
            Assert.IsTrue(registry.Contains(registeredReceiver));
            Assert.IsTrue(registry.Contains(farReceiver));
            Assert.IsTrue(registry.Remove(unregisteredReceiver));

            var start = typeof(TraumaInducer).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(start, "Expected private Start coroutine");
            var routine = start.Invoke(inducer, null) as IEnumerator;
            Assert.IsNotNull(routine);
            Assert.IsTrue(routine.MoveNext());
            Assert.IsInstanceOf<WaitForSeconds>(routine.Current);

            var stopwatch = Stopwatch.StartNew();
            Assert.IsFalse(routine.MoveNext());
            stopwatch.Stop();

            Assert.AreEqual(0.8f * 0.75f, GetTrauma(registeredReceiver), 1e-5f,
                "Registered receiver inside range should receive distance-adjusted stress");
            Assert.AreEqual(0f, GetTrauma(farReceiver), 1e-5f,
                "Registered receiver outside range should not receive stress");
            Assert.AreEqual(0f, GetTrauma(unregisteredReceiver), 1e-6f,
                "Triggering should use the receiver registry instead of scanning the scene");
            Assert.Less(stopwatch.Elapsed.TotalSeconds, 1.0,
                "Triggering in a large scene should not scan the scene");
            UnityEngine.Debug.Log("TraumaInducer registry trigger (" + fillerCount + " filler objects): " +
                      stopwatch.Elapsed.TotalMilliseconds.ToString("F1") + " ms");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Start_IgnoresInactiveReceivers()
        {
            var inducerGo = NewGameObject("Inducer");
            var inducer = inducerGo.AddComponent<TraumaInducer>();
            inducer.Delay = 0.05f;
            inducer.MaximumStress = 1f;
            inducer.Range = 5f;

            var active = NewGameObject("ActiveReceiver");
            var activeReceiver = active.AddComponent<StressReceiver>();
            activeReceiver.enabled = false;

            var inactive = NewGameObject("InactiveReceiver");
            inactive.transform.position = new Vector3(1f, 0f, 0f);
            var inactiveReceiver = inactive.AddComponent<StressReceiver>();
            inactiveReceiver.enabled = false;
            inactive.SetActive(false);

            var deadline = Time.time + 3f;
            while (GetTrauma(activeReceiver) <= 0f && Time.time < deadline)
            {
                yield return null;
            }
            yield return null;

            Assert.AreEqual(1f, GetTrauma(activeReceiver), 1e-4f);
            Assert.AreEqual(0f, GetTrauma(inactiveReceiver), 1e-6f);
        }
    }
}
