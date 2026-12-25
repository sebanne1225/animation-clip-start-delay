using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sebanne.AnimationClipStartDelay.Editor.Tests
{
    public sealed class AnimationClipStartDelayTests
    {
        private string _tempFolder;

        [SetUp]
        public void SetUp()
        {
            string folderName = "__ACSD_Test_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            AssetDatabase.CreateFolder("Assets", folderName);
            _tempFolder = "Assets/" + folderName;
        }

        [TearDown]
        public void TearDown()
        {
            if (!string.IsNullOrEmpty(_tempFolder) && AssetDatabase.IsValidFolder(_tempFolder))
            {
                AssetDatabase.DeleteAsset(_tempFolder);
                AssetDatabase.Refresh();
            }
        }

        private AnimationClip CreateSourceClipWithCurvesAndEvents(out Material matA, out Material matB)
        {
            matA = new Material(Shader.Find("Standard"));
            matB = new Material(Shader.Find("Standard"));
            AssetDatabase.CreateAsset(matA, _tempFolder + "/MatA.mat");
            AssetDatabase.CreateAsset(matB, _tempFolder + "/MatB.mat");

            var clip = new AnimationClip
            {
                name = "SourceMotion",
                frameRate = 60f
            };

            var floatBinding = EditorCurveBinding.FloatCurve("Body", typeof(Transform), "m_LocalPosition.x");
            AnimationUtility.SetEditorCurve(clip, floatBinding, AnimationCurve.Linear(0f, 0f, 1f, 2f));

            var objBinding = EditorCurveBinding.PPtrCurve("Body", typeof(MeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clip, objBinding, new[]
            {
                new ObjectReferenceKeyframe { time = 0f, value = matA },
                new ObjectReferenceKeyframe { time = 0.5f, value = matB }
            });

            AnimationUtility.SetAnimationEvents(clip, new[]
            {
                new AnimationEvent
                {
                    functionName = "OnStep",
                    stringParameter = "left",
                    floatParameter = 1.5f,
                    intParameter = 7,
                    time = 0.25f
                }
            });

            AssetDatabase.CreateAsset(clip, _tempFolder + "/SourceMotion.anim");
            AssetDatabase.SaveAssets();
            return clip;
        }

        [Test]
        public void Validator_ValidatesSecondsAndFramesConversion()
        {
            var clip = CreateSourceClipWithCurvesAndEvents(out _, out _);

            var secRequest = new AnimationClipStartDelayRequest
            {
                SourceClip = clip,
                DelayMode = DelayMode.Seconds,
                DelaySeconds = 0.75f
            };
            Assert.IsTrue(AnimationClipStartDelayValidator.TryValidate(secRequest, out var secResult, out var secErr), secErr);
            Assert.AreEqual(0.75f, secResult.DelaySeconds, 0.0001f);

            var frameRequest = new AnimationClipStartDelayRequest
            {
                SourceClip = clip,
                DelayMode = DelayMode.Frames,
                DelayFrames = 30
            };
            Assert.IsTrue(AnimationClipStartDelayValidator.TryValidate(frameRequest, out var frameResult, out var frameErr), frameErr);
            Assert.AreEqual(0.5f, frameResult.DelaySeconds, 0.0001f);
            Assert.AreEqual(60f, frameResult.FrameRate, 0.0001f);

            var badSecRequest = new AnimationClipStartDelayRequest
            {
                SourceClip = clip,
                DelayMode = DelayMode.Seconds,
                DelaySeconds = 0f
            };
            Assert.IsFalse(AnimationClipStartDelayValidator.TryValidate(badSecRequest, out _, out _));

            var badFrameRequest = new AnimationClipStartDelayRequest
            {
                SourceClip = clip,
                DelayMode = DelayMode.Frames,
                DelayFrames = 0
            };
            Assert.IsFalse(AnimationClipStartDelayValidator.TryValidate(badFrameRequest, out _, out _));
        }

        [Test]
        public void Processor_DryRunAndGenerate_ShiftCurvesAndEvents_NonDestructively()
        {
            var sourceClip = CreateSourceClipWithCurvesAndEvents(out var matA, out var matB);

            var request = new AnimationClipStartDelayRequest
            {
                SourceClip = sourceClip,
                DelayMode = DelayMode.Frames,
                DelayFrames = 30, // 0.5 sec at 60fps
                OutputLocationMode = OutputLocationMode.Custom,
                CustomOutputFolder = _tempFolder + "/Out",
                OutputFileNameBase = "SourceMotion__delayed"
            };

            Assert.IsTrue(AnimationClipStartDelayProcessor.TryDryRun(request, out var dryAnalysis, out var dryErr), dryErr);
            Assert.AreEqual(0.5f, dryAnalysis.DelaySeconds, 0.0001f);
            Assert.AreEqual(1, dryAnalysis.FloatCurveCount);
            Assert.AreEqual(1, dryAnalysis.ObjectReferenceCurveCount);
            Assert.AreEqual(1, dryAnalysis.AnimationEventCount);
            Assert.AreEqual(dryAnalysis.SourceLengthSeconds + 0.5f, dryAnalysis.ResultLengthSeconds, 0.001f);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<AnimationClip>(dryAnalysis.OutputPath));

            Assert.IsTrue(AnimationClipStartDelayProcessor.TryGenerate(request, out var genAnalysis, out var genErr), genErr);
            var generatedClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(genAnalysis.OutputPath);
            Assert.IsNotNull(generatedClip);
            Assert.AreNotSame(sourceClip, generatedClip);

            var floatBinding = EditorCurveBinding.FloatCurve("Body", typeof(Transform), "m_LocalPosition.x");
            var shiftedCurve = AnimationUtility.GetEditorCurve(generatedClip, floatBinding);
            Assert.IsNotNull(shiftedCurve);
            Assert.AreEqual(2, shiftedCurve.keys.Length);
            Assert.AreEqual(0.5f, shiftedCurve.keys[0].time, 0.0001f);
            Assert.AreEqual(1.5f, shiftedCurve.keys[1].time, 0.0001f);

            var objBinding = EditorCurveBinding.PPtrCurve("Body", typeof(MeshRenderer), "m_Materials.Array.data[0]");
            var shiftedObjKeys = AnimationUtility.GetObjectReferenceCurve(generatedClip, objBinding);
            Assert.IsNotNull(shiftedObjKeys);
            Assert.AreEqual(2, shiftedObjKeys.Length);
            Assert.AreEqual(0.5f, shiftedObjKeys[0].time, 0.0001f);
            Assert.AreEqual(matA, shiftedObjKeys[0].value);
            Assert.AreEqual(AssetDatabase.GetAssetPath(matA), AssetDatabase.GetAssetPath(shiftedObjKeys[0].value));
            Assert.AreEqual(1.0f, shiftedObjKeys[1].time, 0.0001f);
            Assert.AreEqual(matB, shiftedObjKeys[1].value);
            Assert.AreEqual(AssetDatabase.GetAssetPath(matB), AssetDatabase.GetAssetPath(shiftedObjKeys[1].value));

            var shiftedEvents = AnimationUtility.GetAnimationEvents(generatedClip);
            Assert.AreEqual(1, shiftedEvents.Length);
            Assert.AreEqual(0.75f, shiftedEvents[0].time, 0.0001f);
            Assert.AreEqual("OnStep", shiftedEvents[0].functionName);
            Assert.AreEqual("left", shiftedEvents[0].stringParameter);
            Assert.AreEqual(7, shiftedEvents[0].intParameter);

            // Original clip remains completely untouched
            var origCurve = AnimationUtility.GetEditorCurve(sourceClip, floatBinding);
            Assert.AreEqual(0f, origCurve.keys[0].time, 0.0001f);
            Assert.AreEqual(1f, origCurve.keys[1].time, 0.0001f);

            var origObjKeys = AnimationUtility.GetObjectReferenceCurve(sourceClip, objBinding);
            Assert.AreEqual(0f, origObjKeys[0].time, 0.0001f);
            Assert.AreEqual(0.5f, origObjKeys[1].time, 0.0001f);

            var origEvents = AnimationUtility.GetAnimationEvents(sourceClip);
            Assert.AreEqual(0.25f, origEvents[0].time, 0.0001f);
        }

        [Test]
        public void Processor_PreventsOverwrite_WhenOutputAlreadyExists()
        {
            var sourceClip = CreateSourceClipWithCurvesAndEvents(out _, out _);

            var request = new AnimationClipStartDelayRequest
            {
                SourceClip = sourceClip,
                DelayMode = DelayMode.Seconds,
                DelaySeconds = 0.25f,
                OutputLocationMode = OutputLocationMode.Custom,
                CustomOutputFolder = _tempFolder + "/Out",
                OutputFileNameBase = "NoOverwriteClip"
            };

            Assert.IsTrue(AnimationClipStartDelayProcessor.TryGenerate(request, out var firstAnalysis, out var firstErr), firstErr);
            var existingClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(firstAnalysis.OutputPath);
            Assert.IsNotNull(existingClip);

            var secondRequest = new AnimationClipStartDelayRequest
            {
                SourceClip = sourceClip,
                DelayMode = DelayMode.Seconds,
                DelaySeconds = 1.0f,
                OutputLocationMode = OutputLocationMode.Custom,
                CustomOutputFolder = _tempFolder + "/Out",
                OutputFileNameBase = "NoOverwriteClip"
            };

            LogAssert.Expect(LogType.Error, new Regex(@"^\[ClipStartDelay\] .*"));
            Assert.IsFalse(AnimationClipStartDelayProcessor.TryGenerate(secondRequest, out _, out var overwriteErr));
            Assert.IsFalse(string.IsNullOrEmpty(overwriteErr));

            // First output remains intact (0.25s delay, not 1.0s)
            var floatBinding = EditorCurveBinding.FloatCurve("Body", typeof(Transform), "m_LocalPosition.x");
            var existingCurve = AnimationUtility.GetEditorCurve(existingClip, floatBinding);
            Assert.AreEqual(0.25f, existingCurve.keys[0].time, 0.0001f);
        }
    }
}
