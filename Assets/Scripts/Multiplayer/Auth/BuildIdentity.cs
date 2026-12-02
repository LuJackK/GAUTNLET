using UnityEngine;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// The version of the network format. Bump it by hand whenever a change means an older
    /// build can no longer talk to a newer one: a broadcast, replicate or reconcile payload, a
    /// SyncVar, a spawnable prefab list, the lobby state. Builds with different protocols are
    /// turned away at the login check (<see cref="GauntletAuthenticator"/>), even from the editor.
    /// </summary>
    public static class NetProtocol
    {
        public const int Version = 11;
    }

    /// <summary>
    /// Which build this process is. A player build reads the id that the build wrote into
    /// <c>Resources/BuildId.txt</c> (the git short hash, with <c>-dirty</c> for uncommitted
    /// changes; written and removed again by <c>BuildIdentityStamp</c> in the editor). The
    /// editor reports <see cref="EditorId"/>.
    /// </summary>
    public static class BuildIdentity
    {
        public const string EditorId = "editor";
        public const string UnknownId = "unknown";
        /// <summary>Name of the text asset under Resources the build writes. Never committed.</summary>
        public const string ResourceName = "BuildId";

        private static string _id;

        public static string Id
        {
            get
            {
                if (_id == null)
                    _id = Load();
                return _id;
            }
        }

        public static bool IsEditorBuild(string id) => id == EditorId;
        public static bool IsDirty(string id) => id != null && id.EndsWith("-dirty");

        private static string Load()
        {
            if (Application.isEditor)
                return EditorId;

            TextAsset asset = Resources.Load<TextAsset>(ResourceName);
            string text = asset != null ? asset.text.Trim() : string.Empty;
            return string.IsNullOrEmpty(text) ? UnknownId : text;
        }
    }
}
