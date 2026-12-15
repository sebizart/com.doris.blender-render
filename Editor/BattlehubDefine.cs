using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Compilation;
using UnityEngine;

namespace Doris.BlenderRender.Editor
{
    [InitializeOnLoad]
    static class BattlehubDefine
    {
        const string Define = "DORIS_BATTLEHUB";
        const string Assembly = "Battlehub.RTEditor";

        static readonly NamedBuildTarget[] Targets =
        {
            NamedBuildTarget.Standalone,
            NamedBuildTarget.Server,
            NamedBuildTarget.Android,
            NamedBuildTarget.iOS,
            NamedBuildTarget.WebGL,
        };

        static BattlehubDefine()
        {
            EditorApplication.delayCall += Sync;
        }

        static void Sync()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                return;
            bool present = CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies).Any(a => a.name == Assembly);
            var active = NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget));
            bool changed = false;
            foreach (var target in Targets.Append(active).Distinct())
            {
                string current;
                try
                {
                    current = PlayerSettings.GetScriptingDefineSymbols(target);
                }
                catch (System.ArgumentException)
                {
                    continue;
                }
                var symbols = current.Split(';').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
                if (symbols.Contains(Define) == present)
                    continue;
                if (!changed)
                    AssetDatabase.MakeEditable("ProjectSettings/ProjectSettings.asset");
                if (present)
                    symbols.Add(Define);
                else
                    symbols.RemoveAll(s => s == Define);
                PlayerSettings.SetScriptingDefineSymbols(target, string.Join(";", symbols));
                changed = true;
            }
            if (changed)
                Debug.Log($"[BlenderRender] Battlehub {(present ? "détecté" : "absent")} : {Define} {(present ? "ajouté" : "retiré")}.");
        }
    }
}
