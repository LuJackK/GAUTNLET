namespace GAUNTLET
{
    /// <summary>
    /// Where the generated dev scenes live. The editor tools that build them and the tests that
    /// load them both read these, so a scene that is moved or renamed is changed here once.
    /// They are paths, not asset GUIDs, because a rebuilt scene gets a new GUID.
    /// </summary>
    public static class DevScenes
    {
        /// <summary>
        /// The blockout gym: grid-sized pieces, two spawn points and a pickup station. Built by
        /// GAUNTLET &gt; Blockout &gt; Rebuild Gym Scene (BlockoutKit.BuildGym), or from a shell
        /// with -executeMethod BlockoutKit.BuildBatch.
        /// </summary>
        public const string BlockoutGym = "Assets/Scenes/Dev/BlockoutGym.unity";

        public const string BlockoutGymRebuildHint =
            "Build it with GAUNTLET > Blockout > Rebuild Gym Scene, or with the editor closed: " +
            "Unity.exe -batchmode -nographics -projectPath . -executeMethod BlockoutKit.BuildBatch";
    }
}
