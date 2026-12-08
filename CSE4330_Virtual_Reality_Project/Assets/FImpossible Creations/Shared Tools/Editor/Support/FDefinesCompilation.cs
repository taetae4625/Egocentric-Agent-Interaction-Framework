// Sometimes we need to be outside editor directory to detect some of the namespaces

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;

namespace FIMSpace.FEditor
{
    /// <summary>
    /// FM: Class with methods to help define if some scripts are inside the project
    /// </summary>
    public sealed class FDefinesCompilation
    {
        // EXAMPLES OF USAGE
        //[InitializeOnLoad]
        //sealed class FIcons_DefineAdressables
        //{
        //    const string define = "ADRESSABLES_IMPORTED";

        //    static FIcons_DefineAdressables()
        //    {
        //        if (FDefinesCompilation.GetTypesInNamespace("UnityEngine.AddressableAssets").Count > 0)
        //            FDefinesCompilation.SetDefine(define);
        //        else
        //            FDefinesCompilation.RemoveDefine(define);
        //    }
        //}
        // THEN IN CODE
        // #if ADRESSABLES_IMPORTED
        // // When adressables are imported inside project
        // #endif


        public static System.Reflection.Assembly[] GetCurrentAssemblies()
        {
#if UNITY_6000_6_OR_NEWER
            var assem = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies();
            var asArray = new System.Reflection.Assembly[assem.Count];
            for( int i = 0; i < assem.Count; i++ ) asArray[i] = assem[i] as System.Reflection.Assembly;
            return asArray;
#else
            return System.AppDomain.CurrentDomain.GetAssemblies();
#endif
        }

        public static List<Type> GetTypesInNamespace(string nameSpace, string root = "Assembly")
        {
            List<Type> childTypes = new List<Type>();

            Type[] types;
            Assembly[] assemblies = GetCurrentAssemblies();
            for (int assemblyId = 0; assemblyId < assemblies.Length; assemblyId++)
            {
                bool can = false;
                if (root == "" || assemblies[assemblyId].FullName.StartsWith("Assembly")) can = true;

                if (can)
                {
                    if (assemblies[assemblyId] != null)
                    {
                        try
                        {
                            types = assemblies[assemblyId].GetTypes();
                            for (int typeI = 0; typeI < types.Length; typeI++)
                                if (!string.IsNullOrEmpty(types[typeI].Namespace))
                                {
                                    if (types[typeI].Namespace.StartsWith(nameSpace))
                                    {
                                        childTypes.Add(types[typeI]);
                                    }
                                }
                        }
                        catch (Exception)
                        {
                            //UnityEngine.Debug.Log("Couldn't Load " + assemblies[assemblyId].GetName());
                            continue;
                        }
                    }
                }
            }

            return childTypes;
        }


        public static void SetDefine(string newDefine)
        {
#if UNITY_2021_2_OR_NEWER
            string buildSettings = PlayerSettings.GetScriptingDefineSymbols(UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup));
#else
            string buildSettings = PlayerSettings.GetScriptingDefineSymbolsForGroup(EditorUserBuildSettings.selectedBuildTargetGroup);
#endif

            if (!buildSettings.Contains(newDefine.ToUpper()))
            {
#if UNITY_2021_2_OR_NEWER
                PlayerSettings.SetScriptingDefineSymbols(UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup), buildSettings + ";" + newDefine.ToUpper());
#else
                PlayerSettings.SetScriptingDefineSymbolsForGroup(EditorUserBuildSettings.selectedBuildTargetGroup, buildSettings + ";" + newDefine.ToUpper());
#endif
            }
        }


        public static void RemoveDefine(string def)
        {
            if (IsDefined(def))
            {
#if UNITY_2021_2_OR_NEWER
                string[] currentDefs = PlayerSettings.GetScriptingDefineSymbols(UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup)).Split(';');
#else
                string[] currentDefs = PlayerSettings.GetScriptingDefineSymbolsForGroup(EditorUserBuildSettings.selectedBuildTargetGroup).Split(';');
#endif
                string newDefs = "";

                for (int i = 0; i < currentDefs.Length; ++i)
                {
                    if (currentDefs[i] != def) newDefs += currentDefs[i] + ";";
                }

#if UNITY_2021_2_OR_NEWER
                PlayerSettings.SetScriptingDefineSymbols(UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup), newDefs);
#else
                PlayerSettings.SetScriptingDefineSymbolsForGroup(EditorUserBuildSettings.selectedBuildTargetGroup, newDefs);
#endif
            }
        }


        public static bool IsDefined(string def)
        {
#if UNITY_2021_2_OR_NEWER
            string[] currentSymbols = PlayerSettings.GetScriptingDefineSymbols(UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup)).Split(';');
#else
            string[] currentSymbols = PlayerSettings.GetScriptingDefineSymbolsForGroup(EditorUserBuildSettings.selectedBuildTargetGroup).Split(';');
#endif
            for (int i = 0; i < currentSymbols.Length; ++i)
            {
                if (currentSymbols[i] == def) return true;
            }

            return false;
        }

    }
}
