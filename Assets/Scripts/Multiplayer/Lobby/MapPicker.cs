using System;
using System.Collections.Generic;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// Chooses the map for a match or a round, on the server only: clients are told the result
    /// (<see cref="LobbyStateBroadcast.currentMap"/>) and never pick. Pure, so it is tested
    /// without a session; <see cref="Lobby.ServerPickNextMap"/> feeds it the build's maps.
    ///
    /// Whether a map can host the player or team count is not known without loading it (spawn
    /// points are scene objects), and today every map can: <c>PlayerSpawnService</c> shares spawn
    /// points between players and falls back to open points when a team has none. The
    /// <c>canHost</c> filter is where a map catalogue would plug in if that stops being true.
    /// </summary>
    public sealed class MapPicker
    {
        private readonly Random _random;

        /// <param name="seed">For tests; null seeds from the clock.</param>
        public MapPicker(int? seed = null)
        {
            _random = seed.HasValue ? new Random(seed.Value) : new Random();
        }

        /// <summary>
        /// The maps <paramref name="settings"/> allow, in a stable order. Specific: its map, if
        /// playable. Random: <paramref name="randomMaps"/>. Pool: the pool's maps that are playable.
        /// Empty when there is nothing to play.
        /// </summary>
        /// <param name="randomMaps">The build's maps for Random (<see cref="LobbyRules.IsRandomCandidate"/>).</param>
        /// <param name="isPlayable">Whether a scene is a playable map in this build; null accepts any name.</param>
        public static List<string> Candidates(LobbySettings settings, IEnumerable<string> randomMaps, Func<string, bool> isPlayable)
        {
            settings = settings.Sanitized();
            var candidates = new List<string>();
            switch (settings.mapMode)
            {
                case MapMode.Specific:
                    AddIfPlayable(candidates, settings.map, isPlayable);
                    break;
                case MapMode.Random:
                    if (randomMaps != null)
                        foreach (string map in randomMaps)
                            AddIfPlayable(candidates, map, isPlayable);
                    break;
                case MapMode.Pool:
                    foreach (string map in settings.mapPool)
                        AddIfPlayable(candidates, map, isPlayable);
                    break;
            }
            return candidates;
        }

        /// <summary>
        /// One of <paramref name="candidates"/>, uniformly, or null when there are none. Not
        /// <paramref name="previous"/> while there is another choice. Maps
        /// <paramref name="canHost"/> rejects are skipped, unless it rejects all of them: then any
        /// candidate is better than no match.
        /// </summary>
        public string Pick(IReadOnlyList<string> candidates, string previous = null, Func<string, bool> canHost = null)
        {
            if (candidates == null || candidates.Count == 0)
                return null;

            var choices = new List<string>(candidates.Count);
            foreach (string map in candidates)
                if (!string.IsNullOrEmpty(map) && !choices.Contains(map) && (canHost == null || canHost(map)))
                    choices.Add(map);
            if (choices.Count == 0)
                foreach (string map in candidates)
                    if (!string.IsNullOrEmpty(map) && !choices.Contains(map))
                        choices.Add(map);
            if (choices.Count == 0)
                return null;

            if (choices.Count > 1 && !string.IsNullOrEmpty(previous))
                choices.Remove(previous);
            return choices[_random.Next(choices.Count)];
        }

        private static void AddIfPlayable(List<string> list, string map, Func<string, bool> isPlayable)
        {
            if (LobbyRules.IsPlayableMap(map, isPlayable) && !list.Contains(map))
                list.Add(map);
        }
    }
}
