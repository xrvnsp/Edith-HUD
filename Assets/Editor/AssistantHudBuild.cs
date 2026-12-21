using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;

/// <summary>
/// The assistant HUD as a Windows program that runs on whatever OpenXR runtime is active on the PC, such as
/// VITURE Liquid.
/// </summary>
internal static class AssistantHudBuild
{
    private const string Scene = "Assets/Scenes/AssistantHud.unity";
    private const string Exe = "Builds/PC/PcVrHud/PcVrHud.exe";
    private const string OpenXRLoader = "UnityEngine.XR.OpenXR.OpenXRLoader";
    private const string HandTrackingFeature = "com.unity.openxr.feature.input.handtracking";
    private const BuildTargetGroup Group = BuildTargetGroup.Standalone;

    [MenuItem("Build/PC VR HUD (OpenXR)")]
    public static void BuildWindows()
    {
        SetupOpenXR();
        Directory.CreateDirectory(Path.GetDirectoryName(Exe));
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { Scene },
            locationPathName = Exe,
            target = BuildTarget.StandaloneWindows64,
            targetGroup = BuildTargetGroup.Standalone,
            options = BuildOptions.None,
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException($"Windows build {report.summary.result}. See the Unity log for details.");
        Debug.Log($"[PcVrHud] Windows build at {report.summary.outputPath}.");
    }

    /// <summary>Turns on the OpenXR loader and the hand tracking feature for Windows. Safe to run again.</summary>
    [MenuItem("Build/Set up PC VR (OpenXR)")]
    public static void SetupOpenXR()
    {
        if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
            throw new InvalidOperationException("XR Plug-in Management is not set up in this project.");

        if (!perTarget.HasSettingsForBuildTarget(Group)) perTarget.CreateDefaultSettingsForBuildTarget(Group);
        if (!perTarget.HasManagerSettingsForBuildTarget(Group)) perTarget.CreateDefaultManagerSettingsForBuildTarget(Group);

        XRGeneralSettings general = perTarget.SettingsForBuildTarget(Group);
        XRManagerSettings manager = perTarget.ManagerSettingsForBuildTarget(Group);
        general.InitManagerOnStart = true;

        // Only the OpenXR loader on Windows: the glasses' own plug-ins are Android-only.
        foreach (var loader in new System.Collections.Generic.List<XRLoader>(manager.activeLoaders))
            if (loader != null && loader.GetType().FullName != OpenXRLoader)
                XRPackageMetadataStore.RemoveLoader(manager, loader.GetType().FullName, Group);
        if (!XRPackageMetadataStore.AssignLoader(manager, OpenXRLoader, Group))
            throw new InvalidOperationException("Could not turn on the OpenXR loader for Windows.");

        // The features exist only after the loader is on.
        FeatureHelpers.RefreshFeatures(Group);
        var hands = FeatureHelpers.GetFeatureWithIdForBuildTarget(Group, HandTrackingFeature);
        if (hands == null)
            throw new InvalidOperationException("The OpenXR hand tracking feature was not found. Is the XR Hands package installed?");
        // Written through the serialized field as well: setting the property alone once left the feature off in the
        // saved settings, and the program then never asked the runtime for hands.
        hands.enabled = true;
        var serialized = new SerializedObject(hands);
        serialized.FindProperty("m_enabled").boolValue = true;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(hands);
        AssetDatabase.SaveAssetIfDirty(hands);

        // Direct3D 11 is what every OpenXR runtime on Windows supports, VITURE Liquid included.
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });

        EditorUtility.SetDirty(general);
        EditorUtility.SetDirty(manager);
        EditorUtility.SetDirty(perTarget);
        AssetDatabase.SaveAssets();
        Debug.Log("[PcVrHud] OpenXR loader and hand tracking are on for Windows.");
    }
}
