using NUnit.Framework;

namespace Fragsurf.ReplayHarness {
    // Tests that load a generated dev scene fail with how to build it, not with a load error.
    internal static class DevSceneAssert {
        public static void Exists(string path, string rebuildHint) {
#if UNITY_EDITOR
            Assert.IsNotNull(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEditor.SceneAsset>(path),
                $"no scene at {path}. {rebuildHint}");
#else
            Assert.Ignore("dev scenes are loaded from the editor's asset database only");
#endif
        }
    }
}
