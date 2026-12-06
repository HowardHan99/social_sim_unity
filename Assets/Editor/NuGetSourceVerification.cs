using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Temporary explicit verification entry point; no startup hook or repair logic.
public static class NuGetSourceVerification
{
    public static void Run()
    {
        try
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name == "NuGetForUnity").ToArray();
            if (assemblies.Length != 1) throw new Exception("Expected exactly one loaded NuGetForUnity assembly.");
            var assembly = assemblies[0];
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(assembly);
            if (package == null || package.name != "com.github-glitchenzo.nugetforunity" || package.version != "4.5.0")
                throw new Exception("Official NuGetForUnity 4.5.0 source package was not loaded.");
            if (!assembly.Location.Replace('\\', '/').Contains("/Library/ScriptAssemblies/"))
                throw new Exception("NuGetForUnity did not load from Unity's compiled script assemblies.");
            if (!EditorApplication.ExecuteMenuItem("NuGet/Restore Packages"))
                throw new Exception("NuGet Restore Packages menu is unavailable.");
            var math = Assembly.Load("MathNet.Numerics");
            var fsharp = Assembly.Load("FSharp.Core");
            var report = "PASS\nUnity: " + Application.unityVersion + "\nPackage: " + package.name + "@" + package.version
                + "\nPackage ID: " + package.packageId + "\nLoaded assembly: " + assembly.Location
                + "\nRestore menu: executed\n" + math.FullName + "\n" + fsharp.FullName + "\n";
            var output = Path.Combine(Directory.GetCurrentDirectory(), "Library", "SEANMaintenance", "nuget-source-verification.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, report);
            Debug.Log("[NuGet source verification] " + report);
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            EditorApplication.Exit(1);
        }
    }
}
