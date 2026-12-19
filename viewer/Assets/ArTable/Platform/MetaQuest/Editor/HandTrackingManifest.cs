using System;
using System.Collections.Generic;
using Unity.XR.Management.AndroidManifest.Editor;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace ArTable.EditorTools
{
    /// <summary>
    /// Quest only lets an app use hand tracking if its manifest asks for it. Unity's Hand Interaction
    /// Profile does not add these entries itself, so this adds them when that profile is enabled.
    /// "required" is false, so controllers keep working too.
    /// </summary>
    internal sealed class HandTrackingManifest : OpenXRFeatureBuildHooks
    {
        public override int callbackOrder => 1;
        public override Type featureType => typeof(HandInteractionProfile);

        protected override void OnPreprocessBuildExt(BuildReport report) { }
        protected override void OnPostGenerateGradleAndroidProjectExt(string path) { }
        protected override void OnPostprocessBuildExt(BuildReport report) { }

        protected override ManifestRequirement ProvideManifestRequirementExt()
        {
            var elements = new List<ManifestElement>();
            var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            var profile = settings != null ? settings.GetFeature<HandInteractionProfile>() : null;
            if (profile != null && profile.enabled)
            {
                elements.Add(Element("uses-permission", "com.oculus.permission.HAND_TRACKING"));
                elements.Add(Element("uses-permission", "android.permission.HAND_TRACKING"));
                var feature = Element("uses-feature", "oculus.software.handtracking");
                feature.Attributes["required"] = "false";
                elements.Add(feature);
            }
            return new ManifestRequirement
            {
                SupportedXRLoaders = new HashSet<Type> { typeof(OpenXRLoader) },
                NewElements = elements,
            };
        }

        private static ManifestElement Element(string tag, string name) => new ManifestElement
        {
            ElementPath = new List<string> { "manifest", tag },
            Attributes = new Dictionary<string, string> { { "name", name } },
        };
    }
}
