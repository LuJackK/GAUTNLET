using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Managing.Logging;
using FishNet.Managing.Server;
using Fragsurf.Movement;
using UnityEngine;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// Server side: counts, per connection, the input frames <see cref="InputSanitizer"/> had to
    /// correct or refuse, and kicks a connection once it reaches
    /// <see cref="InputViolationCounter.DefaultKickThreshold"/>. Counts are per connection, not
    /// per character, so a respawn or a scene change does not reset them. The lobby forgets a
    /// connection when it leaves and everything when the server stops.
    /// </summary>
    public static class ServerInputGuard
    {
        private static readonly Dictionary<int, InputViolationCounter> Counters = new Dictionary<int, InputViolationCounter>();

        /// <summary>Kick threshold for new counters. For tests.</summary>
        public static int KickThreshold { get; set; } = InputViolationCounter.DefaultKickThreshold;

        public static void Report(NetworkConnection connection, InputCorrection corrections, int characterObjectId)
        {
            if (connection == null || !connection.IsValid || corrections == InputCorrection.None)
                return;

            if (!Counters.TryGetValue(connection.ClientId, out InputViolationCounter counter))
            {
                counter = new InputViolationCounter(KickThreshold);
                Counters.Add(connection.ClientId, counter);
            }

            bool kick = counter.Add(corrections);
            if (counter.Count == 1)
                Debug.LogWarning($"[InputGuard] Client {connection.ClientId} sent input that had to be corrected ({corrections}) " +
                                 $"for character {characterObjectId}. Kicked after {counter.Threshold} such frames.");

            if (kick)
            {
                string reason = $"[InputGuard] Kicked client {connection.ClientId} ({connection.GetAddress()}): {counter.Count} input frames " +
                                $"out of range or for another character ({counter.Seen}).";
                Debug.LogWarning(reason);
                connection.Kick(KickReason.ExploitAttempt, LoggingType.Warning, reason);
            }
        }

        public static int CountFor(int clientId) => Counters.TryGetValue(clientId, out InputViolationCounter counter) ? counter.Count : 0;

        public static void Forget(int clientId) => Counters.Remove(clientId);

        public static void Clear() => Counters.Clear();
    }
}
