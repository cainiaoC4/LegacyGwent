using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Headless entry points for scripts/verify_build.ps1 (Unity 2019.4 / C# 7.3).
/// Output directory comes from the GWENT_BUILD_OUT environment variable.
/// Each stage writes a .status file so the PowerShell driver can verify the result
/// even when Unity's own exit code is unreliable in batchmode.
/// </summary>
public static class VerifyBuild
{
    private static string OutDir
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("GWENT_BUILD_OUT");
            if (!string.IsNullOrEmpty(env)) return env;
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i + 1 < args.Length; i++)
                if (args[i] == "-gwentOut") return args[i + 1];
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "build_verify"));
        }
    }

    /// <summary>Reaching this method proves the editor compiled every script without errors.</summary>
    public static void CompileCheck()
    {
        Directory.CreateDirectory(OutDir);
        File.WriteAllText(Path.Combine(OutDir, "compile.status"),
            "OK unity=" + Application.unityVersion + " target=" + EditorUserBuildSettings.activeBuildTarget);
        Debug.Log("[VerifyBuild] COMPILE_OK " + Application.unityVersion);
    }

    public static void BuildAndroid()
    {
        Build("android", BuildTarget.Android, Path.Combine(OutDir, "DiyGwent.apk"));
    }

    public static void BuildWindows()
    {
        Build("windows", BuildTarget.StandaloneWindows64,
            Path.Combine(OutDir, "Windows", "DiyGwent.exe"));
    }

    private static void BuildAddressablesContent()
    {
        AddressablesPlayerBuildResult result;
        AddressableAssetSettings.BuildPlayerContent(out result);
        if (result == null)
            throw new Exception("Addressables BuildPlayerContent returned no result");
        if (!string.IsNullOrEmpty(result.Error))
            throw new Exception("Addressables BuildPlayerContent failed: " + result.Error);
        Debug.Log("[VerifyBuild] ADDRESSABLES_OK locations=" + result.LocationCount
            + " duration=" + result.Duration);
    }

    private static void Build(string name, BuildTarget target, string output)
    {
        Directory.CreateDirectory(OutDir);
        var status = Path.Combine(OutDir, name + ".status");
        try
        {
            if (EditorUserBuildSettings.activeBuildTarget != target)
                throw new Exception("activeBuildTarget is " + EditorUserBuildSettings.activeBuildTarget
                    + ", expected " + target + " (launch Unity with -buildTarget)");

            var scenes = new List<string>();
            foreach (var scene in EditorBuildSettings.scenes)
                if (scene.enabled) scenes.Add(scene.path);
            if (scenes.Count == 0) throw new Exception("No enabled scenes in Build Settings");

            // Addressables 1.18.11 的 catalog/bundle 不会随 BuildPipeline.BuildPlayer 自动生成。
            // 必须在 player 构建之前跑 active player data builder，否则运行时头像/饰品等
            // Addressable 贴图加载失败，UI 退化成白色占位方块。
            BuildAddressablesContent();

            var parent = Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                Directory.CreateDirectory(parent);

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes.ToArray(),
                locationPathName = output,
                target = target,
                options = BuildOptions.None
            });

            var summary = report.summary;
            File.WriteAllText(status, summary.result + " errors=" + summary.totalErrors
                + " warnings=" + summary.totalWarnings + " size=" + summary.totalSize
                + " output=" + output);
            Debug.Log("[VerifyBuild] " + name + " " + summary.result + " " + output);
            if (summary.result != BuildResult.Succeeded)
                throw new Exception("BuildPipeline returned " + summary.result);
        }
        catch (Exception e)
        {
            File.WriteAllText(status, "FAILED " + e.Message);
            Debug.LogError("[VerifyBuild] " + name + " FAILED: " + e);
        }
    }
}
