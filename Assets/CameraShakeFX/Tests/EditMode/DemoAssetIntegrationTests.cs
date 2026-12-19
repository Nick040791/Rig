using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CameraShakeFX.Tests
{
    public class DemoAssetIntegrationTests
    {
        private const string PackageRoot = "Assets/CameraShakeFX";
        private const string ScriptsRoot = PackageRoot + "/Scripts";
        private const string DemoScenePath = PackageRoot + "/Demo/Demo.unity";
        private const string PrefabPath = PackageRoot + "/Demo/Particles/BigExplosion.prefab";

        private const string StressReceiverGuid = "e1ee1c62c905bb24ea7c9cf3d9d40b56";
        private const string TraumaInducerGuid = "47b6b88d425f7234aae309cb9a973743";
        private const string DemoSceneGuid = "7c4ab7c1aaec3a74b98fcd76c8eeb2d2";

        private static readonly string[] PublishedAssetPaths =
        {
            PackageRoot + "/Documentation.pdf",
            DemoScenePath,
            PackageRoot + "/Demo/Materials/Default.mat",
            PackageRoot + "/Demo/Materials/Grid.png",
            PrefabPath,
            PackageRoot + "/Demo/Particles/Materials/DebrisParticle.mat",
            PackageRoot + "/Demo/Particles/Materials/Dust.mat",
            PackageRoot + "/Demo/Particles/Materials/Embers.mat",
            PackageRoot + "/Demo/Particles/Materials/EnergyExplosion.mat",
            PackageRoot + "/Demo/Particles/Materials/ExplosionDistortion.mat",
            PackageRoot + "/Demo/Particles/Materials/Explosion.mat",
            PackageRoot + "/Demo/Particles/Materials/FireExplosion.mat",
            PackageRoot + "/Demo/Particles/Materials/fireball.mat",
            PackageRoot + "/Demo/Particles/Materials/SmokeDark.mat",
            PackageRoot + "/Demo/Particles/Textures/Debris.png",
            PackageRoot + "/Demo/Particles/Textures/Explosion.tif",
            PackageRoot + "/Demo/Particles/Textures/ExplosionEmission.tif",
            PackageRoot + "/Demo/Particles/Textures/FireExplosion.tif",
            PackageRoot + "/Demo/Particles/Textures/RoundSoftParticle.tif",
            PackageRoot + "/Demo/Particles/Textures/SmokePuff01.tif",
            PackageRoot + "/Demo/Particles/Textures/SmokePuff02.png",
            PackageRoot + "/Demo/Particles/Textures/SmokePuffNormal.tif",
            PackageRoot + "/Demo/Particles/Textures/SphereNormal.tif",
            PackageRoot + "/Demo/Particles/Textures/ramp01.png",
            PackageRoot + "/Demo/Particles/Textures/shockwave.tif",
            ScriptsRoot + "/StressReceiver.cs",
            ScriptsRoot + "/TraumaInducer.cs"
        };

        [Test]
        public void PublishedScriptAndSceneGuids_ArePreserved()
        {
            Assert.AreEqual(StressReceiverGuid, AssetDatabase.AssetPathToGUID(ScriptsRoot + "/StressReceiver.cs"));
            Assert.AreEqual(TraumaInducerGuid, AssetDatabase.AssetPathToGUID(ScriptsRoot + "/TraumaInducer.cs"));
            Assert.AreEqual(DemoSceneGuid, AssetDatabase.AssetPathToGUID(DemoScenePath));
        }

        [Test]
        public void PublishedPackageAssets_ArePresentAndLoad()
        {
            Assert.AreEqual(27, PublishedAssetPaths.Length, "The published 1.0 package contains 27 asset files");
            foreach (var path in PublishedAssetPaths)
            {
                Assert.IsNotNull(AssetDatabase.LoadMainAssetAtPath(path), "Missing or unloadable published asset: " + path);
            }
        }

        [Test]
        public void DemoPrefab_ContainsPublishedParticleSystems()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);

            Assert.IsNotNull(prefab);
            Assert.AreEqual("BigExplosion", prefab.name);
            Assert.GreaterOrEqual(prefab.GetComponentsInChildren<ParticleSystem>(true).Length, 8);
            Assert.GreaterOrEqual(prefab.GetComponentsInChildren<ParticleSystemRenderer>(true).Length, 8);
        }

        [Test]
        public void DemoScene_LoadsWithPublishedCameraAndExplosionComponents()
        {
            var scene = EditorSceneManager.OpenScene(DemoScenePath, OpenSceneMode.Additive);
            try
            {
                Assert.IsTrue(scene.IsValid());

                StressReceiver receiver = null;
                TraumaInducer inducer = null;
                Camera mainCamera = null;

                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var candidate in root.GetComponentsInChildren<StressReceiver>(true))
                    {
                        if (receiver == null)
                        {
                            receiver = candidate;
                        }
                    }

                    foreach (var candidate in root.GetComponentsInChildren<TraumaInducer>(true))
                    {
                        if (inducer == null)
                        {
                            inducer = candidate;
                        }
                    }

                    foreach (var candidate in root.GetComponentsInChildren<Camera>(true))
                    {
                        if (candidate.name == "Main Camera")
                        {
                            mainCamera = candidate;
                        }
                    }
                }

                Assert.IsNotNull(mainCamera, "Demo scene should contain the Main Camera");
                Assert.IsNotNull(receiver, "Demo scene should contain a StressReceiver component");
                Assert.IsNotNull(inducer, "Demo scene should contain a TraumaInducer component");
                Assert.AreSame(receiver, mainCamera.GetComponent<StressReceiver>(),
                    "Main Camera should carry the demo StressReceiver");

                Assert.AreEqual(1f, receiver.TraumaExponent);
                Assert.AreEqual(new Vector3(5f, 5f, 5f), receiver.MaximumAngularShake);
                Assert.AreEqual(new Vector3(0.75f, 0.75f, 0.75f), receiver.MaximumTranslationShake);

                Assert.AreEqual(1f, inducer.Delay);
                Assert.AreEqual(0.6f, inducer.MaximumStress);
                Assert.AreEqual(45f, inducer.Range);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test]
        public void DemoScene_TraumaInducerAppliesExpectedStressToCamera()
        {
            var scene = EditorSceneManager.OpenScene(DemoScenePath, OpenSceneMode.Additive);
            try
            {
                StressReceiver receiver = null;
                TraumaInducer inducer = null;

                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var candidate in root.GetComponentsInChildren<StressReceiver>(true))
                    {
                        if (receiver == null)
                        {
                            receiver = candidate;
                        }
                    }

                    foreach (var candidate in root.GetComponentsInChildren<TraumaInducer>(true))
                    {
                        if (inducer == null)
                        {
                            inducer = candidate;
                        }
                    }
                }

                Assert.IsNotNull(receiver);
                Assert.IsNotNull(inducer);

                var distance = Vector3.Distance(inducer.transform.position, receiver.transform.position);
                var distance01 = Mathf.Clamp01(distance / inducer.Range);
                var expectedStress = (1f - Mathf.Pow(distance01, 2f)) * inducer.MaximumStress;
                Assert.Greater(expectedStress, 0f, "Demo camera should be within the explosion range");

                var start = typeof(TraumaInducer).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(start);
                var routine = start.Invoke(inducer, null) as IEnumerator;
                Assert.IsNotNull(routine);
                Assert.IsTrue(routine.MoveNext());
                Assert.IsFalse(routine.MoveNext());

                var traumaField = typeof(StressReceiver).GetField("_trauma", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(traumaField);
                var actualStress = (float)traumaField.GetValue(receiver);
                Assert.AreEqual(expectedStress, actualStress, 1e-5f);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test]
        public void DemoAssets_HaveNoUnresolvedAssetGuids()
        {
            var knownGuids = new HashSet<string>();
            foreach (var metaPath in Directory.GetFiles(PackageRoot, "*.meta", SearchOption.AllDirectories))
            {
                foreach (Match match in Regex.Matches(File.ReadAllText(metaPath), @"^guid: ([0-9a-fA-F]{32})", RegexOptions.Multiline))
                {
                    knownGuids.Add(match.Groups[1].Value);
                }
            }

            var assetExtensions = new HashSet<string> { ".mat", ".unity", ".prefab" };
            var unresolved = new List<string>();
            foreach (var path in Directory.GetFiles(PackageRoot + "/Demo", "*.*", SearchOption.AllDirectories))
            {
                if (!assetExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
                {
                    continue;
                }

                foreach (Match match in Regex.Matches(File.ReadAllText(path), @"guid: ([0-9a-fA-F]{32})"))
                {
                    var guid = match.Groups[1].Value;
                    // GUIDs starting with 0000000000000000 are Unity's built-in resources and shaders.
                    if (guid.StartsWith("0000000000000000") || knownGuids.Contains(guid))
                    {
                        continue;
                    }

                    unresolved.Add(path + " references missing GUID " + guid);
                }
            }

            CollectionAssert.IsEmpty(unresolved,
                "Demo materials, scene, or prefab reference assets missing from the package:\n" + string.Join("\n", unresolved));
        }
    }
}
